using System.Collections.ObjectModel;
using Workbench.App.Threading;
using Workbench.Core.Sessions;

namespace Workbench.App.Sessions;

/// <summary>
/// The one layer between the session manager's background-thread events and the UI (WB-030,
/// spec 2.8, NFR-04). It subscribes to <see cref="ISessionManager"/>, queues what arrives (a
/// handler does nothing else, as the manager requires), and on a short timer applies the queue to
/// observable collections on the UI thread, in the order it arrived. No view model subscribes to
/// the manager or touches a thread.
/// </summary>
/// <remarks>
/// A flush applies at most <see cref="MaxItemsPerPass"/> items and posts itself again for the
/// rest, so a burst of 10,000 entries is many short UI turns and input stays responsive. One
/// feed serves the whole app: <see cref="Sessions"/> is the session list and
/// <see cref="OpenTranscript"/> gives the live transcript of one session.
/// </remarks>
internal sealed class SessionFeed : IDisposable
{
    /// <summary>How long a batch collects before it is applied.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(50);

    /// <summary>The most items one UI turn applies.</summary>
    public const int MaxItemsPerPass = 1_000;

    /// <summary>The most entries a transcript keeps; the oldest are dropped from the view, the journal keeps them.</summary>
    public const int MaxTranscriptEntries = 100_000;

    private readonly ISessionManager _manager;
    private readonly IUiDispatcher _ui;
    private readonly TimeSpan _interval;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private readonly ObservableCollection<SessionInfo> _sessions = [];
    private readonly Dictionary<SessionId, TranscriptFeed> _open = [];

    // Written by the manager's threads under _gate; swapped into the drains on the UI thread.
    private List<SessionNotification> _sessionQueue = [];
    private List<SessionEntryNotification> _entryQueue = [];
    private bool _scheduled;
    private bool _disposed;

    // Owned by the UI thread.
    private readonly Queue<SessionNotification> _sessionDrain = new();
    private readonly Queue<SessionEntryNotification> _entryDrain = new();

    /// <summary>Starts following <paramref name="manager"/>. Call it on the UI thread.</summary>
    public SessionFeed(ISessionManager manager, IUiDispatcher ui, TimeProvider time, TimeSpan? interval = null)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(time);
        UiThread.Require(ui);

        _manager = manager;
        _ui = ui;
        _interval = interval ?? DefaultInterval;
        Sessions = new ReadOnlyObservableCollection<SessionInfo>(_sessions);
        _timer = time.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        // Subscribe first, then take the snapshot: a change between the two arrives twice, and
        // applying a session twice is harmless.
        manager.SessionChanged += OnSessionChanged;
        manager.EntryRecorded += OnEntryRecorded;
        foreach (var info in manager.List())
        {
            Upsert(info);
        }
    }

    /// <summary>Every session the manager lists, in the order they appeared. Changes only on the UI thread.</summary>
    public ReadOnlyObservableCollection<SessionInfo> Sessions { get; }

    /// <summary>
    /// Starts following the transcript of <paramref name="id"/>, beginning with what the manager
    /// has buffered. Returns the open feed if there is one. Dispose it when the screen closes.
    /// </summary>
    public TranscriptFeed OpenTranscript(SessionId id)
    {
        UiThread.Require(_ui);
        ObjectDisposedException.ThrowIf(_disposed, this);

        TranscriptFeed feed;
        lock (_gate)
        {
            if (_open.TryGetValue(id, out var existing))
            {
                return existing;
            }

            // Registered before the snapshot is read: an entry made after the snapshot is queued.
            feed = new TranscriptFeed(id, MaxTranscriptEntries, Close);
            _open.Add(id, feed);
        }

        if (_manager.Transcript(id) is { Count: > 0 } snapshot)
        {
            feed.Apply(snapshot);
        }

        return feed;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _sessionQueue.Clear();
            _entryQueue.Clear();
        }

        _manager.SessionChanged -= OnSessionChanged;
        _manager.EntryRecorded -= OnEntryRecorded;
        _timer.Dispose();
    }

    private void Close(TranscriptFeed feed)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(feed.SessionId, out var current) && ReferenceEquals(current, feed))
            {
                _open.Remove(feed.SessionId);
            }
        }
    }

    // Background threads. Nothing but queueing: the manager holds its own lock around these.
    private void OnSessionChanged(object? sender, SessionNotification notification)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _sessionQueue.Add(notification);
            Schedule();
        }
    }

    private void OnEntryRecorded(object? sender, SessionEntryNotification notification)
    {
        lock (_gate)
        {
            // An unopened transcript is not followed: opening it reads the manager's buffer.
            if (_disposed || !_open.ContainsKey(notification.SessionId))
            {
                return;
            }

            _entryQueue.Add(notification);
            Schedule();
        }
    }

    /// <summary>Arms the flush timer if none is pending. Call with <c>_gate</c> held.</summary>
    private void Schedule()
    {
        if (!_scheduled)
        {
            _scheduled = true;
            _timer.Change(_interval, Timeout.InfiniteTimeSpan);
        }
    }

    // Timer thread.
    private void OnTimer(object? state) => _ui.Post(Flush);

    // UI thread.
    private void Flush()
    {
        UiThread.Require(_ui);

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var notification in _sessionQueue)
            {
                _sessionDrain.Enqueue(notification);
            }

            foreach (var notification in _entryQueue)
            {
                _entryDrain.Enqueue(notification);
            }

            _sessionQueue = [];
            _entryQueue = [];
        }

        var budget = MaxItemsPerPass;
        while (budget > 0 && _sessionDrain.TryDequeue(out var notification))
        {
            Apply(notification);
            budget--;
        }

        if (budget > 0 && _entryDrain.Count > 0)
        {
            ApplyEntries(budget);
        }

        if (_sessionDrain.Count > 0 || _entryDrain.Count > 0)
        {
            _ui.Post(Flush);
            return;
        }

        lock (_gate)
        {
            if (_sessionQueue.Count > 0 || _entryQueue.Count > 0)
            {
                _timer.Change(_interval, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _scheduled = false;
            }
        }
    }

    private void ApplyEntries(int budget)
    {
        var bySession = new Dictionary<SessionId, List<TranscriptEntry>>();
        var order = new List<SessionId>();
        while (budget-- > 0 && _entryDrain.TryDequeue(out var notification))
        {
            if (!bySession.TryGetValue(notification.SessionId, out var list))
            {
                bySession[notification.SessionId] = list = [];
                order.Add(notification.SessionId);
            }

            list.Add(notification.Entry);
        }

        foreach (var id in order)
        {
            TranscriptFeed? feed;
            lock (_gate)
            {
                _open.TryGetValue(id, out feed);
            }

            feed?.Apply(bySession[id]);
        }
    }

    private void Apply(SessionNotification notification)
    {
        if (notification.Kind == SessionNotificationKind.Removed)
        {
            var index = IndexOf(notification.Session.Id);
            if (index >= 0)
            {
                _sessions.RemoveAt(index);
            }

            return;
        }

        Upsert(notification.Session);
    }

    private void Upsert(SessionInfo info)
    {
        var index = IndexOf(info.Id);
        if (index < 0)
        {
            _sessions.Add(info);
        }
        else if (info.LastActivityAt >= _sessions[index].LastActivityAt)
        {
            // An older copy (the snapshot raced a queued event) never replaces a newer one.
            _sessions[index] = info;
        }
    }

    private int IndexOf(SessionId id)
    {
        for (var i = 0; i < _sessions.Count; i++)
        {
            if (_sessions[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}

using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Core.Sessions;

/// <summary>What is waiting for the user.</summary>
public enum NeedsYouKind
{
    /// <summary>A pending approval.</summary>
    Approval,

    /// <summary>A session that finished its turn and awaits input.</summary>
    Input,
}

/// <summary>One thing that needs the user.</summary>
/// <param name="Kind">An approval or a request for input.</param>
/// <param name="SessionId">The session it belongs to.</param>
/// <param name="Since">When it began waiting; the list is ordered by this, oldest first.</param>
/// <param name="Approval">The pending approval, for <see cref="NeedsYouKind.Approval"/>.</param>
/// <param name="Member">The team member the approval came from, for approvals.</param>
public sealed record NeedsYouItem(
    NeedsYouKind Kind,
    SessionId SessionId,
    DateTimeOffset Since,
    ApprovalRequest? Approval,
    ApprovalMember? Member);

/// <summary>
/// One answer to "what needs me right now" (FR-09, WB-039): every pending approval and every
/// session awaiting input, across all sessions, oldest first. It is the one source the inbox, the
/// tray and notifications read. An item is gone as soon as it is answered or its session ends.
/// </summary>
/// <remarks>
/// It follows the broker's <see cref="IApprovalBroker.PendingChanged"/> and the session manager's
/// notifications, keeps its own copy of the session views, and never calls back into the manager
/// except to attribute an approval. <see cref="Changed"/> is raised outside this class's lock, only
/// when the list differs, so a handler may read <see cref="Items"/>.
/// </remarks>
public sealed class NeedsYouList : IDisposable
{
    private readonly ISessionManager _sessions;
    private readonly IApprovalBroker _broker;
    private readonly Lock _gate = new();
    private readonly Dictionary<SessionId, SessionInfo> _known = [];
    private IReadOnlyList<NeedsYouItem> _items = [];
    private bool _disposed;

    /// <summary>Starts following <paramref name="sessions"/> and <paramref name="broker"/>.</summary>
    public NeedsYouList(ISessionManager sessions, IApprovalBroker broker)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(broker);
        _sessions = sessions;
        _broker = broker;
        sessions.SessionChanged += OnSessionChanged;
        sessions.EntryRecorded += OnEntryRecorded;
        broker.PendingChanged += OnPendingChanged;
        lock (_gate)
        {
            foreach (var info in sessions.List())
            {
                _known[info.Id] = info;
            }
        }

        Refresh();
    }

    /// <summary>Raised after <see cref="Items"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Everything that needs the user, oldest first.</summary>
    public IReadOnlyList<NeedsYouItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items;
            }
        }
    }

    /// <summary>The number of items.</summary>
    public int Count => Items.Count;

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _sessions.SessionChanged -= OnSessionChanged;
        _sessions.EntryRecorded -= OnEntryRecorded;
        _broker.PendingChanged -= OnPendingChanged;
    }

    private void OnSessionChanged(object? sender, SessionNotification notification)
    {
        lock (_gate)
        {
            if (notification.Kind == SessionNotificationKind.Removed)
            {
                _known.Remove(notification.Session.Id);
            }
            else
            {
                _known[notification.Session.Id] = notification.Session;
            }
        }

        Refresh();
    }

    /// <summary>
    /// Who asked is learned from tool-call and dispatch events, which can arrive after the approval
    /// is pending. Those entries re-read the attribution; an item then differs and
    /// <see cref="Changed"/> is raised, so a card never keeps a stale "unknown member".
    /// </summary>
    private void OnEntryRecorded(object? sender, SessionEntryNotification notification)
    {
        if (notification.Entry.Kind is TranscriptEntryKind.ToolCall or TranscriptEntryKind.MemberDispatch)
        {
            bool any;
            lock (_gate)
            {
                any = _items.Any(item => item.Kind == NeedsYouKind.Approval && item.SessionId == notification.SessionId);
            }

            if (any)
            {
                Refresh();
            }
        }
    }

    private void OnPendingChanged(object? sender, EventArgs e) => Refresh();

    private void Refresh()
    {
        bool changed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var next = Build();
            changed = !_items.Select(Key).SequenceEqual(next.Select(Key));
            _items = next;
        }

        if (changed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static (NeedsYouKind, SessionId, ApprovalId?, DateTimeOffset, ApprovalMember?) Key(NeedsYouItem item) =>
        (item.Kind, item.SessionId, item.Approval?.Id, item.Since, item.Member);

    private List<NeedsYouItem> Build()
    {
        var items = new List<NeedsYouItem>();
        foreach (var request in _broker.Pending)
        {
            if (_sessions.OriginOf(request) is { } origin
                && _known.TryGetValue(origin.SessionId, out var info)
                && info.EndedAt is null)
            {
                items.Add(new NeedsYouItem(NeedsYouKind.Approval, origin.SessionId, request.RequestedAt, request, origin.Member));
            }
        }

        foreach (var info in _known.Values)
        {
            if (info.Status == SessionStatus.AwaitingInput && info.EndedAt is null)
            {
                items.Add(new NeedsYouItem(NeedsYouKind.Input, info.Id, info.LastActivityAt, null, null));
            }
        }

        return [.. items.OrderBy(item => item.Since).ThenBy(item => item.SessionId.ToString(), StringComparer.Ordinal).ThenBy(item => item.Approval?.Id.ToString(), StringComparer.Ordinal)];
    }
}

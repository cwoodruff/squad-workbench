using Workbench.App.Sessions;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// An <see cref="ISessionManager"/> a UI test drives by hand: it raises the notifications the
/// real manager would, from whichever thread the test chooses, and records what the app asked it
/// to do. Not a runtime fake: the scripted runtime is used where a test wants the real manager.
/// </summary>
internal sealed class FakeSessionManager : ISessionManager
{
    private readonly Lock _gate = new();
    private readonly List<SessionInfo> _sessions = [];
    private readonly Dictionary<SessionId, List<TranscriptEntry>> _transcripts = [];
    private readonly List<StartSessionRequest> _started = [];
    private readonly List<SessionId> _stopped = [];

    public event EventHandler<SessionNotification>? SessionChanged;

    public event EventHandler<SessionEntryNotification>? EntryRecorded;

    /// <summary>The number of subscribers, to prove the feed unsubscribes.</summary>
    public int Subscribers => (SessionChanged?.GetInvocationList().Length ?? 0) + (EntryRecorded?.GetInvocationList().Length ?? 0);

    public IReadOnlyList<StartSessionRequest> Started
    {
        get
        {
            lock (_gate)
            {
                return [.. _started];
            }
        }
    }

    public IReadOnlyList<SessionId> Stopped
    {
        get
        {
            lock (_gate)
            {
                return [.. _stopped];
            }
        }
    }

    /// <summary>What <see cref="StartAsync"/> answers with; null makes it build a Running session.</summary>
    public Func<StartSessionRequest, SessionInfo>? OnStart { get; set; }

    /// <summary>What <see cref="StartAsync"/> throws, when set.</summary>
    public Exception? StartFailure { get; set; }

    /// <summary>What <see cref="StopAsync"/> throws, when set.</summary>
    public Exception? StopFailure { get; set; }

    public static SessionInfo Info(
        SessionId id,
        SessionStatus status = SessionStatus.Running,
        string workingDirectory = "/work/project",
        string prompt = "do the thing",
        DateTimeOffset? at = null,
        AgentResolution? agent = null,
        int pendingApprovals = 0,
        ExitReason? exitReason = null,
        DateTimeOffset? endedAt = null,
        DateTimeOffset? createdAt = null)
    {
        var time = at ?? new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var needsYou = status is SessionStatus.AwaitingApproval or SessionStatus.AwaitingInput || pendingApprovals > 0;
        return new SessionInfo(id, status, workingDirectory, prompt, agent, createdAt ?? time, time, endedAt, exitReason, pendingApprovals, needsYou);
    }

    /// <summary>Lists the session without raising a notification, as if it existed before the app opened.</summary>
    public void Seed(SessionInfo info, params TranscriptEntry[] transcript)
    {
        lock (_gate)
        {
            _sessions.Add(info);
            _transcripts[info.Id] = [.. transcript];
        }
    }

    /// <summary>Records a session change and raises its notification on the calling thread.</summary>
    public void Raise(SessionNotificationKind kind, SessionInfo info)
    {
        lock (_gate)
        {
            var index = _sessions.FindIndex(s => s.Id == info.Id);
            if (kind == SessionNotificationKind.Removed)
            {
                if (index >= 0)
                {
                    _sessions.RemoveAt(index);
                }
            }
            else if (index >= 0)
            {
                _sessions[index] = info;
            }
            else
            {
                _sessions.Add(info);
            }
        }

        SessionChanged?.Invoke(this, new SessionNotification(kind, info));
    }

    /// <summary>Records an entry and raises its notification on the calling thread.</summary>
    public void Raise(SessionId id, TranscriptEntry entry)
    {
        lock (_gate)
        {
            if (!_transcripts.TryGetValue(id, out var list))
            {
                _transcripts[id] = list = [];
            }

            var index = list.FindIndex(e => e.Sequence == entry.Sequence);
            if (index >= 0)
            {
                list[index] = entry;
            }
            else
            {
                list.Add(entry);
            }
        }

        EntryRecorded?.Invoke(this, new SessionEntryNotification(id, entry));
    }

    public Task<SessionInfo> StartAsync(StartSessionRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            _started.Add(request);
        }

        if (StartFailure is { } failure)
        {
            return Task.FromException<SessionInfo>(failure);
        }

        var info = OnStart?.Invoke(request) ?? Info(SessionId.New(), workingDirectory: request.WorkingDirectory, prompt: request.Prompt);
        Raise(SessionNotificationKind.Added, info);
        return Task.FromResult(info);
    }

    /// <summary>What <see cref="Find"/> throws, when set.</summary>
    public Exception? FindFailure { get; set; }

    public SessionInfo? Find(SessionId id)
    {
        if (FindFailure is { } failure)
        {
            throw failure;
        }

        lock (_gate)
        {
            return _sessions.Find(s => s.Id == id);
        }
    }

    public IReadOnlyList<SessionInfo> List()
    {
        lock (_gate)
        {
            return [.. _sessions];
        }
    }

    public IReadOnlyList<TranscriptEntry>? Transcript(SessionId id)
    {
        lock (_gate)
        {
            return _transcripts.TryGetValue(id, out var list) ? [.. list] : null;
        }
    }

    public Task StopAsync(SessionId id, CancellationToken ct)
    {
        lock (_gate)
        {
            _stopped.Add(id);
        }

        if (StopFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        var info = Find(id) ?? throw new KeyNotFoundException();
        Raise(SessionNotificationKind.Changed, info with { Status = SessionStatus.Stopped, ExitReason = ExitReason.StoppedByUser, LastActivityAt = info.LastActivityAt.AddSeconds(1), EndedAt = info.LastActivityAt.AddSeconds(1) });
        return Task.CompletedTask;
    }

    /// <summary>What <see cref="OriginOf"/> answers; null attributes no request.</summary>
    public Func<ApprovalRequest, ApprovalOrigin?>? Origins { get; set; }

    public ApprovalOrigin? OriginOf(ApprovalRequest request) => Origins?.Invoke(request);

    public List<(SessionId Id, string Input)> Sent { get; } = [];

    public SendInputResult SendResult { get; set; } = SendInputResult.Accepted;

    public Task<SendInputResult> SendAsync(SessionId id, string input, CancellationToken ct)
    {
        Sent.Add((id, input));
        return Task.FromResult(SendResult);
    }

    /// <summary>Each <see cref="StopAllAsync"/> call, with the sessions it ended.</summary>
    public List<IReadOnlyList<SessionId>> StoppedAll { get; } = [];

    /// <summary>Whether <see cref="StopAllAsync"/> ends the running sessions; false models one that will not stop.</summary>
    public bool StopAllEnds { get; set; } = true;

    /// <summary>What <see cref="StopAllAsync"/> throws after doing its work, when set.</summary>
    public Exception? StopAllFailure { get; set; }

    /// <summary>Runs at the start of <see cref="StopAllAsync"/>, to model something happening while sessions stop.</summary>
    public Action? OnStopAll { get; set; }

    public Task StopAllAsync(CancellationToken ct)
    {
        OnStopAll?.Invoke();
        var open = List().Where(info => !SessionText.IsFinished(info.Status)).Select(info => info.Id).ToList();
        StoppedAll.Add(open);
        if (StopAllEnds)
        {
            foreach (var id in open)
            {
                var info = Find(id)!;
                Raise(SessionNotificationKind.Changed, info with { Status = SessionStatus.Stopped, ExitReason = ExitReason.StoppedByUser, LastActivityAt = info.LastActivityAt.AddSeconds(1), EndedAt = info.LastActivityAt.AddSeconds(1) });
            }
        }

        return StopAllFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
    }

    public Task<SessionInfo> WaitForEndAsync(SessionId id, CancellationToken ct) => Task.FromResult(Find(id) ?? throw new KeyNotFoundException());

    public bool Remove(SessionId id)
    {
        var info = Find(id);
        if (info is null)
        {
            return false;
        }

        Raise(SessionNotificationKind.Removed, info);
        return true;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// A UI dispatcher that runs posted work when the test says so, on the thread that built it.
/// <see cref="CheckAccess"/> is true only there, so an off-thread call is caught.
/// </summary>
internal sealed class ManualUiDispatcher : Workbench.App.Threading.IUiDispatcher
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly Lock _gate = new();
    private readonly Queue<Action> _posted = new();
    private TaskCompletionSource _postedSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long? _hangGuardEnds;

    /// <summary>
    /// How long one test may wait in <see cref="RunUntil"/> in all, counted from its first wait. A
    /// guard against a hang, never a pass condition: every wait wakes on the event itself.
    /// </summary>
    public static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(60);

    /// <summary>How many posted actions have run: one per UI turn.</summary>
    public int Turns { get; private set; }

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _thread;

    public void Post(Action action)
    {
        lock (_gate)
        {
            _posted.Enqueue(action);
            _postedSignal.TrySetResult();
        }
    }

    /// <summary>
    /// Runs posted work on the calling (UI) thread until <paramref name="task"/> completes. It sleeps
    /// until work is posted or the task completes, so it never polls the clock. If neither happens
    /// before the test's <see cref="HangGuard"/> runs out or the test is cancelled, it fails the test.
    /// </summary>
    public void RunUntil(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        _hangGuardEnds ??= Environment.TickCount64 + (long)HangGuard.TotalMilliseconds;
        while (true)
        {
            // Take a fresh signal before draining: work posted from here on completes it, so no wake is lost.
            Task posted;
            lock (_gate)
            {
                if (_postedSignal.Task.IsCompleted)
                {
                    _postedSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }

                posted = _postedSignal.Task;
            }

            Drain();
            if (task.IsCompleted)
            {
                return;
            }

            var left = (int)Math.Max(0, _hangGuardEnds.Value - Environment.TickCount64);
            var woke = Task.WaitAny([posted, task], left, TestContext.Current.CancellationToken);
            Assert.True(woke >= 0, $"Nothing was posted and the task did not complete within the hang guard ({HangGuard.TotalSeconds} s).");
        }
    }

    /// <summary>Runs what has been posted so far, plus anything those actions post, on the calling (UI) thread.</summary>
    public void Drain()
    {
        while (true)
        {
            Action? next;
            lock (_gate)
            {
                if (!_posted.TryDequeue(out next))
                {
                    return;
                }
            }

            next();
            Turns++;
        }
    }

    /// <summary>Runs only the actions posted now, not those they post: one UI turn each.</summary>
    public int DrainOnePass()
    {
        Action[] batch;
        lock (_gate)
        {
            batch = [.. _posted];
            _posted.Clear();
        }

        foreach (var action in batch)
        {
            action();
            Turns++;
        }

        return batch.Length;
    }
}

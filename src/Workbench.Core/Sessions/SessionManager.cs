using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Settings;

namespace Workbench.Core.Sessions;

/// <summary>Builds the real <see cref="ISessionManager"/> over a runtime (WB-027).</summary>
public static class SessionManagerFactory
{
    /// <summary>Creates a manager that journals under <paramref name="settings"/>' data folder.</summary>
    public static ISessionManager Create(ISessionRuntime runtime, SessionManagerSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(runtime);

        settings ??= new SessionManagerSettings();
        var table = new SystemProcessTable();
        UserDirectories directories = settings.DataRoot is { } root ? UserDirectories.ForRoot(root) : UserDirectories.ForCurrentUser();
        return new SessionManager(
            runtime,
            new JsonlSessionJournal(directories),
            new ProcessRecordStore(directories),
            new SessionStopper(table),
            table,
            settings.ApprovalBroker ?? new DenyAllApprovalBroker(),
            settings.SessionLimit,
            TimeProvider.System);
    }
}

/// <summary>
/// The session manager (WB-027, FR-03, FR-25). Owns every live session: start, get, list, stop,
/// stop-all, notifications, the session limit, the process record (written once the runtime reports
/// its processes, updated when they change, cleared only after the stop confirms they are gone) and
/// a clean shutdown.
/// </summary>
internal sealed class SessionManager : ISessionManager
{
    private static readonly TimeSpan PumpEndWait = TimeSpan.FromSeconds(5);

    // A backstop only: once the runtime is disposed its event stream ends (IRuntimeSession), so the
    // pump reaches the end of what is left in the stream well within this unless the runtime breaks
    // that contract. It keeps a broken runtime from hanging the close for ever (#180).
    private static readonly TimeSpan DrainWait = TimeSpan.FromSeconds(30);

    private readonly ISessionRuntime _runtime;

    private readonly IJournal _journal;

    private readonly IProcessRecordStore _records;

    private readonly SessionStopper _stopper;

    private readonly IApprovalBroker _broker;

    private readonly IProcessTable _table;

    private readonly int _limit;

    private readonly TimeProvider _time;

    private readonly Lock _gate = new();

    private readonly Dictionary<SessionId, Live> _sessions = [];

    private bool _disposed;

    public SessionManager(
        ISessionRuntime runtime,
        IJournal journal,
        IProcessRecordStore records,
        SessionStopper stopper,
        IProcessTable table,
        IApprovalBroker broker,
        int sessionLimit,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(stopper);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentOutOfRangeException.ThrowIfLessThan(sessionLimit, 1);

        _runtime = runtime;
        _journal = journal;
        _records = records;
        _stopper = stopper;
        _table = table;
        _broker = broker;
        _limit = sessionLimit;
        _time = time;
    }

    public event EventHandler<SessionNotification>? SessionChanged;

    public event EventHandler<SessionEntryNotification>? EntryRecorded;

    public async Task<SessionInfo> StartAsync(StartSessionRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Path.IsPathFullyQualified(request.WorkingDirectory) || !Directory.Exists(request.WorkingDirectory))
        {
            throw new ArgumentException("The working directory must be an absolute path to an existing folder.", nameof(request));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        if (request.Model is not null && !_runtime.Capabilities.ModelSelection)
        {
            // Refused before the session exists, so nothing is listed, journaled or started (#163).
            throw new NotSupportedException("This runtime does not support choosing a model. Leave the model on automatic.");
        }

        var session = new Session(SessionId.New(), request.WorkingDirectory, request.Prompt, _time)
        {
            RequestedAgent = request.Agent,

            // Set only after the refusal above, so the journal header and the Info tab name the model the runtime is given.
            Model = request.Model,
        };
        var live = new Live(session);

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_sessions.Values.Count(entry => !entry.Session.IsTerminal) >= _limit)
            {
                throw new SessionLimitExceededException(_limit);
            }

            live.Writer = _journal.Create(JournalHeader.For(session));
            live.Recorder = new TranscriptRecorder(session, live.Writer);
            _sessions[session.Id] = live;
        }

        session.StatusChanged += (_, _) => Notify(SessionNotificationKind.Changed, live);
        live.Recorder.EntryRecorded += (_, entry) => EntryRecorded?.Invoke(this, new SessionEntryNotification(session.Id, entry));
        Notify(SessionNotificationKind.Added, live);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, live.StartCts.Token);
        IRuntimeSession runtimeSession;
        try
        {
            live.Recorder.AddUserEntry(request.Prompt, _time.GetUtcNow());
            runtimeSession = await _runtime.StartAsync(
                new SessionStartRequest
                {
                    WorkingDirectory = request.WorkingDirectory,
                    ApprovalBroker = new JournaledApprovalBroker(_broker, live.Recorder),
                    Prompt = request.Prompt,
                    Agent = request.Agent,
                    Model = request.Model,
                },
                linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await FinishFailedStartAsync(live, ExitReason.StoppedBeforeStart, "Stopped before the runtime started.").ConfigureAwait(false);
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await FinishFailedStartAsync(live, ExitReason.StartFailed, exception.Message).ConfigureAwait(false);
            throw;
        }

        live.Runtime = runtimeSession;
        live.Agent = runtimeSession.Agent;
        session.AttachRuntimeSession(runtimeSession.SessionId);
        session.SetEffectiveAgent(runtimeSession.Agent.Effective);
        RefreshProcessRecord(live);

        if (live.StartCts.IsCancellationRequested || ct.IsCancellationRequested)
        {
            // The start returned although a stop (or the caller) asked it not to: stop it as a running session (spec 2.9, S3).
            await StopCoreAsync(live, CancellationToken.None).ConfigureAwait(false);
            throw new OperationCanceledException("The session was stopped while it was starting.");
        }

        var running = session.TransitionTo(SessionStatus.Running);
        live.Writer!.AppendState(running);
        live.Pump = Task.Run(() => PumpAsync(live), CancellationToken.None);
        return ToInfo(live);
    }

    public SessionInfo? Find(SessionId id)
    {
        lock (_gate)
        {
            return _sessions.TryGetValue(id, out var live) ? ToInfo(live) : null;
        }
    }

    public IReadOnlyList<SessionInfo> List()
    {
        lock (_gate)
        {
            return [.. _sessions.Values.Select(ToInfo).OrderBy(info => info.CreatedAt).ThenBy(info => info.Id.Value)];
        }
    }

    public IReadOnlyList<TranscriptEntry>? Transcript(SessionId id) => Lookup(id)?.Recorder!.Snapshot();

    public ApprovalOrigin? OriginOf(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Live? found;
        lock (_gate)
        {
            found = _sessions.Values.FirstOrDefault(live => live.Session.RuntimeSessionId == request.SessionId);
        }

        return found?.Recorder is { } recorder
            ? new ApprovalOrigin(found.Session.Id, recorder.Members.MemberOf(request.ToolCallId))
            : null;
    }

    public async Task<SendInputResult> SendAsync(SessionId id, string input, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var live = Lookup(id) ?? throw new KeyNotFoundException($"No session {id}.");

        if (string.IsNullOrWhiteSpace(input))
        {
            return SendInputResult.Refused("There is nothing to send: the message is empty.");
        }

        var runtime = live.Runtime;
        if (runtime is null || !live.Recorder!.TryRecordInput(input, _time.GetUtcNow()))
        {
            return SendInputResult.Refused(NotAwaitingReason(live.Session.Status));
        }

        try
        {
            await runtime.SendAsync(input, ct).ConfigureAwait(false);
            return SendInputResult.Accepted;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or OperationCanceledException)
        {
            live.Recorder.UndoInputMove();
            return exception is OperationCanceledException
                ? SendInputResult.Refused("The send was cancelled.")
                : SendInputResult.Refused("The runtime did not accept the input: " + exception.Message);
        }
    }

    private static string NotAwaitingReason(SessionStatus status) => status switch
    {
        SessionStatus.AwaitingApproval => "The session is waiting for an approval, not for input. Decide the approval first.",
        SessionStatus.Starting => "The session is still starting and cannot take input yet.",
        SessionStatus.Running => "The session is working. It accepts input only while it waits for it.",
        _ => $"The session is {status} and takes no input.",
    };

    public Task StopAsync(SessionId id, CancellationToken ct) =>
        StopCoreAsync(Lookup(id) ?? throw new KeyNotFoundException($"No session {id}."), ct);

    public async Task StopAllAsync(CancellationToken ct)
    {
        List<Live> open;
        lock (_gate)
        {
            open = [.. _sessions.Values.Where(live => !live.Ended.Task.IsCompleted)];
        }

        var stops = open.Select(live => StopCoreAsync(live, ct)).ToList();
        try
        {
            await Task.WhenAll(stops).ConfigureAwait(false);
        }
        catch (Exception) when (stops.Count > 0)
        {
            // Every stop ran to its end; report all failures together.
            throw new AggregateException(stops.Where(stop => stop.IsFaulted).SelectMany(stop => stop.Exception!.InnerExceptions));
        }
    }

    public async Task<SessionInfo> WaitForEndAsync(SessionId id, CancellationToken ct)
    {
        var live = Lookup(id) ?? throw new KeyNotFoundException($"No session {id}.");
        await live.Ended.Task.WaitAsync(ct).ConfigureAwait(false);
        return ToInfo(live);
    }

    public bool Remove(SessionId id)
    {
        Live? removed;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(id, out removed) || !removed.Ended.Task.IsCompleted)
            {
                return false;
            }

            _sessions.Remove(id);
        }

        Notify(SessionNotificationKind.Removed, removed);
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        try
        {
            await StopAllAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            List<Live> all;
            lock (_gate)
            {
                all = [.. _sessions.Values];
            }

            foreach (var live in all)
            {
                live.StartCts.Dispose();
            }
        }
    }

    private Live? Lookup(SessionId id)
    {
        lock (_gate)
        {
            return _sessions.GetValueOrDefault(id);
        }
    }

    private SessionInfo ToInfo(Live live)
    {
        var session = live.Session;
        return new SessionInfo(
            session.Id,
            session.Status,
            session.WorkingDirectory,
            session.Prompt,
            live.Agent,
            session.CreatedAt,
            session.LastActivityAt,
            session.EndedAt,
            session.ExitReason,
            session.PendingApprovalCount,
            session.NeedsYou)
        {
            Model = session.Model,
            JournalPath = Path.Combine(_journal.Directory, JournalFormat.JournalFileName(session.Id)),
        };
    }

    private void Notify(SessionNotificationKind kind, Live live) =>
        SessionChanged?.Invoke(this, new SessionNotification(kind, ToInfo(live)));

    private Task StopCoreAsync(Live live, CancellationToken ct)
    {
        lock (live.Gate)
        {
            if (live.StopTask is { IsFaulted: false })
            {
                return live.StopTask;
            }

            // A first stop, or a retry after one that failed.
            return live.StopTask = RunStopAsync(live, ct);
        }
    }

    private async Task RunStopAsync(Live live, CancellationToken ct)
    {
        if (live.Session.Status == SessionStatus.Starting && live.Runtime is null)
        {
            // Cancels the start; StartAsync moves the session to Failed and settles it.
            await live.StartCts.CancelAsync().ConfigureAwait(false);
            await live.Ended.Task.WaitAsync(ct).ConfigureAwait(false);
            return;
        }

        await _stopper.StopAsync(live.Session, live.Runtime, live.Processes, live.Writer, ct).ConfigureAwait(false);
        await SettleAsync(live).ConfigureAwait(false);
    }

    private async Task FinishFailedStartAsync(Live live, ExitReason reason, string detail)
    {
        if (reason == ExitReason.StoppedBeforeStart)
        {
            await _stopper.StopAsync(live.Session, null, live.Processes, live.Writer, CancellationToken.None).ConfigureAwait(false);
        }
        else if (!live.Session.IsTerminal)
        {
            live.Writer!.AppendState(live.Session.TransitionTo(SessionStatus.Failed, reason, detail));
        }

        await SettleAsync(live).ConfigureAwait(false);
    }

    private async Task PumpAsync(Live live)
    {
        var session = live.Session;
        try
        {
            try
            {
                await foreach (var runtimeEvent in live.Runtime!.Events.ConfigureAwait(false))
                {
                    live.Recorder!.Apply(runtimeEvent);
                    RefreshProcessRecord(live);
                }
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                live.Recorder!.Apply(new SessionFailed
                {
                    Sequence = -1,
                    Timestamp = _time.GetUtcNow(),
                    Reason = $"The runtime's event stream failed ({exception.GetType().Name}).",
                });
            }

            if (!session.IsTerminal && session.Status != SessionStatus.Stopping)
            {
                // The stream ended without a result: the runtime is gone.
                live.Recorder!.Apply(new SessionFailed { Sequence = -1, Timestamp = _time.GetUtcNow(), Reason = "The runtime ended the session without a result." });
            }
        }
        finally
        {
            // Every event the runtime published is applied: the close may journal what is still open.
            live.Drained.TrySetResult();
        }

        if (session.Status is SessionStatus.Completed or SessionStatus.Failed)
        {
            await SettleAfterEndAsync(live).ConfigureAwait(false);
        }
    }

    private async Task SettleAfterEndAsync(Live live)
    {
        try
        {
            // The session ended by itself: make sure nothing it started is still running.
            await _stopper.StopAsync(live.Session, live.Runtime, live.Processes, live.Writer, CancellationToken.None).ConfigureAwait(false);
            await SettleAsync(live, fromPump: true).ConfigureAwait(false);
        }
        catch (SessionStopException)
        {
            // The process record stays for the next start's orphan check (WB-064); the session is still over.
            await CloseAsync(live, clearRecord: false).ConfigureAwait(false);
        }
    }

    /// <summary>Waits for the event stream, disposes the runtime, clears the record, completes the journal, marks the end.</summary>
    private Task SettleAsync(Live live, bool fromPump = false)
    {
        lock (live.Gate)
        {
            return live.Settling ??= SettleCoreAsync(live, fromPump);
        }
    }

    private async Task SettleCoreAsync(Live live, bool fromPump)
    {
        if (!fromPump && live.Pump is { } pump)
        {
            try
            {
                await pump.WaitAsync(PumpEndWait).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The stream did not end by itself; the runtime is disposed next, which ends it.
            }
        }

        // The stop confirmed every recorded process is gone (a failed confirm threw before here).
        await CloseAsync(live, clearRecord: true).ConfigureAwait(false);
    }

    private async Task CloseAsync(Live live, bool clearRecord)
    {
        if (live.Runtime is { } runtime)
        {
            await runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (live.Pump is not null)
        {
            // The runtime is disposed, so its event stream has ended: wait for the pump to apply
            // what is left in it before the open approvals are journaled. An allow the adapter
            // published sits in the stream until then, and journaling the approval first would
            // record the wrong outcome and drop the real one (#180, FR-23). Not the pump task
            // itself: when the session ended by itself, this close runs inside it.
            try
            {
                await live.Drained.Task.WaitAsync(DrainWait).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // The runtime broke its contract and its stream did not end. CloseApprovals never
                // journals an allow it has no report of as anything but unconfirmed.
            }
        }

        if (clearRecord)
        {
            _records.Clear(live.Session.Id);
        }

        // Every request the broker held for the session is journaled with its outcome, however a
        // decision or a stop raced the adapter's events (#180).
        live.Recorder!.CloseApprovals(_time.GetUtcNow());

        var session = live.Session;
        if (session.IsTerminal && session.ExitReason is { } reason)
        {
            live.Writer!.Complete(new JournalEnd(session.EndedAt ?? _time.GetUtcNow(), session.Status, reason));
        }

        live.Writer!.Dispose();
        live.Ended.TrySetResult();
    }

    private void RefreshProcessRecord(Live live)
    {
        if (live.Runtime is null)
        {
            return;
        }

        var ids = live.Runtime.ProcessIds.Order().ToList();
        lock (live.Gate)
        {
            if (ids.SequenceEqual(live.KnownIds))
            {
                return;
            }

            live.KnownIds = ids;
            foreach (var pid in ids.Where(pid => live.Processes.All(record => record.Pid != pid)))
            {
                if (_table.Capture(pid) is { } captured)
                {
                    live.Processes.Add(captured);
                }
            }

            if (live.Processes.Count > 0)
            {
                _records.Write(live.Session.Id, [.. live.Processes]);
            }
        }
    }

    private sealed class Live(Session session)
    {
        public Session Session { get; } = session;

        public Lock Gate { get; } = new();

        public ISessionJournalWriter? Writer { get; set; }

        public TranscriptRecorder? Recorder { get; set; }

        public IRuntimeSession? Runtime { get; set; }

        public AgentResolution? Agent { get; set; }

        public CancellationTokenSource StartCts { get; } = new();

        public Task? Pump { get; set; }

        /// <summary>Completed once the pump has applied the last event of the runtime's stream.</summary>
        public TaskCompletionSource Drained { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task? StopTask { get; set; }

        public Task? Settling { get; set; }

        public List<ProcessRecord> Processes { get; } = [];

        public List<int> KnownIds { get; set; } = [];

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

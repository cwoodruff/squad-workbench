using System.Runtime.CompilerServices;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Approvals;

/// <summary>
/// #180: a request the broker registered is always journaled, with its outcome, however a decision
/// or a stop races the adapter's announcement or the pump falls behind the adapter's outcome event.
/// The tests of a race with the announcement never wait for it.
/// </summary>
public sealed partial class ApprovalJournalTests
{
    [Theory]
    [InlineData(null, "cancelled")]
    [InlineData("allow", "unconfirmed")]
    [InlineData("deny", "denied")]
    [InlineData("expire", "expired")]
    [Trait("Security", "SEC-01")]
    public async Task ARequestWhoseAnnouncementIsOvertakenByAStopIsJournaledWithItsOutcome(string? decision, string outcome)
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        using var stopAsked = new ManualResetEventSlim();
        var registered = new TaskCompletionSource<ApprovalRequest>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Runs on the adapter's thread after the broker registered the request and before the
        // adapter announces it: decide it, then hold the adapter until the session is stopping, so
        // the announcement is refused.
        var holding = new HoldingBroker(broker, request =>
        {
            Decide(broker, request.Id, decision);
            registered.TrySetResult(request);
            Assert.True(stopAsked.Wait(TimeSpan.FromSeconds(15)));
        });
        var runtime = new WatchedRuntime(new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), _time), stopAsked);
        var manager = Create(runtime, holding);
        var info = await manager.StartAsync(StartRequest(), Ct);

        var request = await registered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await manager.StopAsync(info.Id, Ct);

        // The race really happened: the adapter never announced the request, and denied it.
        Assert.False(runtime.Session!.Announced);
        Assert.Equal(ApprovalDecision.Deny, runtime.Session.Inner.ReturnedDecisions["p1"]);

        var entries = Approvals(_root.Journal.Read(info.Id));
        Assert.Equal([(request.Id.ToString(), "requested"), (request.Id.ToString(), outcome)], entries.Select(Parse));
        Assert.Contains("Command: touch marker.txt", entries[0].Text, StringComparison.Ordinal);
        Assert.Contains("Paths: marker.txt", entries[0].Text, StringComparison.Ordinal);
        Assert.Equal("t1", entries[0].ToolCallId);
        Assert.Empty(broker.Pending);
    }

    /// <summary>
    /// A regression guard, not proof of the #180 fix: it passes with the fix reverted too, because
    /// the fake announces the request after the decision anyway. It pins that a decision racing the
    /// announcement still journals request, then outcome, once (WB-044).
    /// </summary>
    [Theory]
    [InlineData("allow", "allowed")]
    [InlineData("deny", "denied")]
    [InlineData("expire", "expired")]
    public async Task ADecisionBeforeTheAnnouncementIsJournaledAfterItsRequest(string decision, string outcome)
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var registered = new TaskCompletionSource<ApprovalRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = new HoldingBroker(broker, request =>
        {
            Decide(broker, request.Id, decision);
            registered.TrySetResult(request);
        });
        var manager = Create(new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), _time), holding);
        var info = await manager.StartAsync(StartRequest(), Ct);

        var request = await registered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await manager.WaitForEndAsync(info.Id, Ct);

        Assert.Equal(
            [(request.Id.ToString(), "requested"), (request.Id.ToString(), outcome)],
            Approvals(_root.Journal.Read(info.Id)).Select(Parse));
    }

    // --- The recorder and the session's broker alone ---

    [Fact]
    [Trait("Category", "WB-044")]
    public void ARegisteredRequestThatIsNeverAnnouncedIsJournaledAsCancelledWhenTheSessionCloses()
    {
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var broker = new ApprovalBroker();
        var sessionBroker = new JournaledApprovalBroker(broker, recorder);
        var id = ApprovalId.New();

        _ = sessionBroker.RequestAsync(Card(id, "rm -rf build", ["build"]), Ct);
        Assert.Empty(Approvals(_root.Journal.Read(session.Id)));

        recorder.CloseApprovals(JournalTestRoot.T0.AddMinutes(1));

        var entries = Approvals(_root.Journal.Read(session.Id));
        Assert.Equal([(id.ToString(), "requested"), (id.ToString(), "cancelled")], entries.Select(Parse));
        Assert.Contains("Command: rm -rf build", entries[0].Text, StringComparison.Ordinal);
        Assert.Equal(JournalTestRoot.T0, entries[0].Time);
        Assert.Equal(JournalTestRoot.T0.AddMinutes(1), entries[1].Time);
    }

    [Theory]
    [InlineData(ApprovalState.Denied, "denied")]
    [InlineData(ApprovalState.Expired, "expired")]
    [InlineData(ApprovalState.Cancelled, "cancelled")]
    [InlineData(ApprovalState.Allowed, "unconfirmed")]
    [InlineData(ApprovalState.Pending, "cancelled")]
    [Trait("Category", "WB-044")]
    public void AnOutcomeTheAdapterNeverReportedIsTheBrokersDenialOrCancelled(ApprovalState brokerState, string journaled)
    {
        // The Copilot adapter's order: announce, then register; then no outcome event is recorded.
        // A denial is journaled as such. An allow is journaled as unconfirmed, never as cancelled:
        // the adapter allows once it has published the event, so a missing report does not mean
        // the runtime was denied (#180).
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var broker = new ApprovalBroker();
        var sessionBroker = new JournaledApprovalBroker(broker, recorder);
        var id = ApprovalId.New();
        using var stop = new CancellationTokenSource();

        recorder.Apply(Requested(id, Card(id, "ls")));
        _ = sessionBroker.RequestAsync(Card(id, "ls"), stop.Token);
        if (brokerState == ApprovalState.Cancelled)
        {
            stop.Cancel();
        }

        Decide(broker, id, brokerState switch
        {
            ApprovalState.Allowed => "allow",
            ApprovalState.Denied => "deny",
            ApprovalState.Expired => "expire",
            _ => null,
        });

        recorder.CloseApprovals(JournalTestRoot.T0.AddMinutes(1));

        Assert.Equal([(id.ToString(), "requested"), (id.ToString(), journaled)], Approvals(_root.Journal.Read(session.Id)).Select(Parse));
    }

    [Fact]
    [Trait("Category", "WB-044")]
    public async Task AnAllowThePumpHasNotReadWhenTheStopStopsWaitingIsJournaledAsAllowed()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var runtime = new HeldRuntime(new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), _time));
        var manager = Create(runtime, broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        var held = await WaitForPendingAsync(broker, manager, info.Id, 1);

        // The adapter publishes the allow and returns it to the runtime; the pump is held before it
        // reads the allow, until the runtime is disposed. The stop's wait for the pump (5 s) runs
        // out first, so the close starts with the allow still unread in the stream.
        broker.Decide(held[0].Id, ApprovalDecision.AllowOnce);
        await runtime.Session!.Holding.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        await manager.StopAsync(info.Id, Ct);

        Assert.True(runtime.Session.ReleasedByDispose);
        Assert.Equal(ApprovalDecision.AllowOnce, runtime.Session.Inner.ReturnedDecisions["p1"]);
        var id = held[0].Id.ToString();
        Assert.Equal([(id, "requested"), (id, "allowed")], Approvals(_root.Journal.Read(info.Id)).Select(Parse));
    }

    [Fact]
    [Trait("Category", "WB-044")]
    public void ApprovalsStillOpenWhenTheSessionClosesAreJournaledOldestFirst()
    {
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var sessionBroker = new JournaledApprovalBroker(new ApprovalBroker(), recorder);
        ApprovalId[] ids = [ApprovalId.New(), ApprovalId.New(), ApprovalId.New(), ApprovalId.New()];

        _ = sessionBroker.RequestAsync(Card(ids[0], "a"), Ct);
        _ = sessionBroker.RequestAsync(Card(ids[1], "b"), Ct);
        _ = sessionBroker.RequestAsync(Card(ids[2], "c"), Ct);

        // Settling the first frees its slot and the fourth takes it, so the order the approvals
        // are stored in would put the fourth first; the close journals them in the order they came.
        recorder.Apply(Resolved(ids[0], ApprovalState.Denied));
        _ = sessionBroker.RequestAsync(Card(ids[3], "d"), Ct);
        recorder.CloseApprovals(JournalTestRoot.T0.AddMinutes(1));

        Assert.Equal(
            ids.SelectMany((id, index) => new[] { (id.ToString(), "requested"), (id.ToString(), index == 0 ? "denied" : "cancelled") }),
            Approvals(_root.Journal.Read(session.Id)).Select(Parse));
    }

    [Fact]
    public void AnOutcomeForARegisteredRequestThatWasNotAnnouncedJournalsTheRequestFirst()
    {
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var sessionBroker = new JournaledApprovalBroker(new ApprovalBroker(), recorder);
        var id = ApprovalId.New();

        _ = sessionBroker.RequestAsync(Card(id, "make"), Ct);
        recorder.Apply(Resolved(id, ApprovalState.Denied));

        // A late announcement, or a second outcome, is not journaled again and awaits nothing.
        recorder.Apply(Requested(id, Card(id, "make")));
        recorder.Apply(Resolved(id, ApprovalState.Allowed));
        recorder.CloseApprovals(JournalTestRoot.T0.AddMinutes(1));

        var entries = Approvals(_root.Journal.Read(session.Id));
        Assert.Equal([(id.ToString(), "requested"), (id.ToString(), "denied")], entries.Select(Parse));
        Assert.Contains("Command: make", entries[0].Text, StringComparison.Ordinal);
        Assert.Equal(SessionStatus.Running, session.Status);
        Assert.Equal(0, session.PendingApprovalCount);
    }

    [Fact]
    public void ARequestTheBrokerRefusedIsNotJournaled()
    {
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var sessionBroker = new JournaledApprovalBroker(new ApprovalBroker(), recorder);

        Assert.Throws<ArgumentException>(() => { _ = sessionBroker.RequestAsync(Card(default, "ls"), Ct); });
        recorder.CloseApprovals(JournalTestRoot.T0);

        Assert.Empty(Approvals(_root.Journal.Read(session.Id)));
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public void OnceTheJournalIsClosedARequestIsRefusedAndNeverReachesTheBroker()
    {
        var (recorder, session, writer) = NewRecorder();
        using var journal = writer;
        var broker = new ApprovalBroker();
        var sessionBroker = new JournaledApprovalBroker(broker, recorder);
        recorder.CloseApprovals(JournalTestRoot.T0);

        var id = ApprovalId.New();
        Assert.Throws<InvalidOperationException>(() => { _ = sessionBroker.RequestAsync(Card(id, "ls"), Ct); });

        Assert.Empty(broker.Pending);
        Assert.False(broker.TryDecide(id, ApprovalDecision.AllowOnce));
        recorder.Apply(Requested(id, Card(id, "ls")));
        Assert.Empty(Approvals(_root.Journal.Read(session.Id)));
    }

    private static void Decide(ApprovalBroker broker, ApprovalId id, string? decision)
    {
        switch (decision)
        {
            case "allow":
                broker.Decide(id, ApprovalDecision.AllowOnce);
                break;
            case "deny":
                broker.Decide(id, ApprovalDecision.Deny);
                break;
            case "expire":
                broker.Expire(id);
                break;
        }
    }

    private SessionManager Create(ISessionRuntime runtime, IApprovalBroker broker)
    {
        var manager = new SessionManager(
            runtime,
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            broker,
            4,
            _time);
        _managers.Add(manager);
        return manager;
    }

    /// <summary>The shared broker, with a hook that runs after it registered a request and before the call returns.</summary>
    private sealed class HoldingBroker(ApprovalBroker inner, Action<ApprovalRequest> registered) : IApprovalBroker
    {
        public IReadOnlyList<ApprovalRequest> Pending => inner.Pending;

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            var task = inner.RequestAsync(request, ct);
            registered(request);
            return task;
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => inner.Decide(id, decision);
    }

    /// <summary>The fake runtime, its pump held at the first outcome event until the runtime is disposed.</summary>
    private sealed class HeldRuntime(FakeSessionRuntime inner) : ISessionRuntime
    {
        public HeldSession? Session { get; private set; }

        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct) =>
            Session = new HeldSession(await inner.StartAsync(request, ct));
    }

    private sealed class HeldSession(FakeRuntimeSession inner) : IRuntimeSession
    {
        private readonly TaskCompletionSource _holding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeRuntimeSession Inner => inner;

        /// <summary>Completes when the pump has been handed the outcome event and is held before applying it.</summary>
        public Task Holding => _holding.Task;

        /// <summary>Whether the pump was still held when the runtime was disposed.</summary>
        public bool ReleasedByDispose { get; private set; }

        public string SessionId => inner.SessionId;

        public IAsyncEnumerable<RuntimeEvent> Events => Hold();

        public IReadOnlyCollection<int> ProcessIds => inner.ProcessIds;

        public AgentResolution Agent => inner.Agent;

        public Task SendAsync(string input, CancellationToken ct) => inner.SendAsync(input, ct);

        public Task StopAsync(CancellationToken ct) => inner.StopAsync(ct);

        public async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            ReleasedByDispose = _holding.Task.IsCompleted && !_release.Task.IsCompleted;
            _release.TrySetResult();
        }

        private async IAsyncEnumerable<RuntimeEvent> Hold([EnumeratorCancellation] CancellationToken ct = default)
        {
            await foreach (var runtimeEvent in inner.Events.WithCancellation(ct))
            {
                if (runtimeEvent is PermissionResolved && _holding.TrySetResult())
                {
                    // Held until the runtime is disposed, and a little after: the pump is still
                    // behind when the close would journal the open approvals. The delay only makes
                    // a close that does not wait for the pump fail every time; a close that waits
                    // passes whatever its length.
                    await _release.Task;
                    await Task.Delay(TimeSpan.FromMilliseconds(250), CancellationToken.None);
                }

                yield return runtimeEvent;
            }
        }
    }

    /// <summary>The fake runtime, telling when a stop was asked and whether a request was announced.</summary>
    private sealed class WatchedRuntime(FakeSessionRuntime inner, ManualResetEventSlim stopAsked) : ISessionRuntime
    {
        public WatchedSession? Session { get; private set; }

        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct) =>
            Session = new WatchedSession(await inner.StartAsync(request, ct), stopAsked);
    }

    private sealed class WatchedSession(FakeRuntimeSession inner, ManualResetEventSlim stopAsked) : IRuntimeSession
    {
        private volatile bool _announced;

        public FakeRuntimeSession Inner => inner;

        public bool Announced => _announced;

        public string SessionId => inner.SessionId;

        public IAsyncEnumerable<RuntimeEvent> Events => Watch();

        public IReadOnlyCollection<int> ProcessIds => inner.ProcessIds;

        public AgentResolution Agent => inner.Agent;

        public Task SendAsync(string input, CancellationToken ct) => inner.SendAsync(input, ct);

        public Task StopAsync(CancellationToken ct)
        {
            // The fake refuses every announcement from the moment StopAsync is called.
            var stop = inner.StopAsync(ct);
            stopAsked.Set();
            return stop;
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();

        private async IAsyncEnumerable<RuntimeEvent> Watch([EnumeratorCancellation] CancellationToken ct = default)
        {
            await foreach (var runtimeEvent in inner.Events.WithCancellation(ct))
            {
                if (runtimeEvent is PermissionRequested)
                {
                    _announced = true;
                }

                yield return runtimeEvent;
            }
        }
    }
}

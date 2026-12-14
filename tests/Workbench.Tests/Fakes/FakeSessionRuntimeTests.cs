using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Fakes;

/// <summary>
/// The fake runtime of WB-013 keeps the WB-012 adapter contract: a full session with an approval
/// runs on the fake alone (acceptance criterion 1), the broker holds a request before it is
/// announced, allow comes only from <c>AllowOnce</c>, every other exit denies, and the end of a
/// session cancels what is pending before the sequence ends.
/// </summary>
public sealed class FakeSessionRuntimeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static SessionStartRequest Request(IApprovalBroker broker) =>
        new() { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = broker, Prompt = "p" };

    /// <summary>
    /// Acceptance criterion 1: a full session with an approval, using only the fake runtime. The
    /// test plays the human: it finds the request pending when it is announced and allows it once.
    /// </summary>
    [Fact]
    public async Task FullSessionWithAnApprovalRunsOnTheFakeRuntimeAlone()
    {
        var broker = new FakeApprovalBroker();
        var clock = new ManualTimeProvider();
        ISessionRuntime runtime = new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), clock);
        var tracker = new SessionStateTracker();
        var events = new List<RuntimeEvent>();
        ApprovalRequest? held = null;

        await using var session = await runtime.StartAsync(Request(broker), Ct);
        using var stopClock = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var advancing = KeepAdvancingAsync(clock, stopClock.Token);

        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            events.Add(runtimeEvent);
            tracker.Apply(runtimeEvent);

            if (runtimeEvent is PermissionRequested requested)
            {
                held = Assert.Single(broker.Pending);
                Assert.Equal(requested.ApprovalId, held.Id);
                Assert.Equal(SessionStatus.AwaitingApproval, tracker.Current);
                broker.Decide(requested.ApprovalId, ApprovalDecision.AllowOnce);
            }
        }

        await stopClock.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => advancing);

        RuntimeEventAssert.FollowsContract(events);
        RuntimeEventAssert.InOrder(
            events,
            "SessionNotice:Started",
            "ToolCallStarted",
            "PermissionRequested",
            "PermissionResolved:Allowed",
            "ToolCallFinished:Succeeded",
            "AssistantText",
            "SessionCompleted");
        Assert.Equal(
            [SessionStatus.Running, SessionStatus.AwaitingApproval, SessionStatus.Running, SessionStatus.Completed],
            tracker.States);

        Assert.NotNull(held);
        Assert.Equal(session.SessionId, held.SessionId);
        Assert.Equal(PermissionKind.Shell, held.Kind);
        Assert.Equal("shell", held.RuntimeKind);
        Assert.Equal("touch marker.txt", held.CommandOrTarget);
        Assert.Equal("t1", held.ToolCallId);
        Assert.Equal(ApprovalState.Allowed, broker.StateOf(held.Id));
        Assert.Same(ApprovalDecision.AllowOnce, ((FakeRuntimeSession)session).ReturnedDecisions["p1"]);
        Assert.Empty(broker.Pending);
    }

    [Fact]
    public async Task ADeniedRequestIsDeniedToTheRuntimeAndItsToolCallFails()
    {
        var (session, broker, time) = await StartAsync("one-approval");
        await using var owned = session;

        var events = await PlayAsync(session, time, onRequested: requested => broker.Decide(requested.ApprovalId, ApprovalDecision.Deny));

        RuntimeEventAssert.FollowsContract(events);
        Assert.Contains("PermissionResolved:Denied", events.Select(RuntimeEventAssert.Describe));
        Assert.Contains("ToolCallFinished:Failed", events.Select(RuntimeEventAssert.Describe));
        Assert.Same(ApprovalDecision.Deny, session.ReturnedDecisions["p1"]);
    }

    /// <summary>
    /// WB-012b: <see cref="PermissionResolved.Outcome"/> is the <see cref="ApprovalResolution.State"/>
    /// the broker returned, for each of the four outcomes, so an expired request is told from a
    /// denied one. Only Allowed reaches the runtime as allow.
    /// </summary>
    [Theory]
    [InlineData(ApprovalState.Allowed)]
    [InlineData(ApprovalState.Denied)]
    [InlineData(ApprovalState.Expired)]
    [InlineData(ApprovalState.Cancelled)]
    public async Task PermissionResolvedReportsTheStateOfTheBrokersResolution(ApprovalState expected)
    {
        var inner = new FakeApprovalBroker();
        var broker = new RecordingBroker(inner);
        var time = new ManualTimeProvider();
        await using var session = await new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), time).StartAsync(Request(broker), Ct);
        using var stopClock = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var advancing = KeepAdvancingAsync(time, stopClock.Token);
        var events = new List<RuntimeEvent>();

        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            events.Add(runtimeEvent);
            if (runtimeEvent is not PermissionRequested requested)
            {
                continue;
            }

            switch (expected)
            {
                case ApprovalState.Allowed:
                    inner.Decide(requested.ApprovalId, ApprovalDecision.AllowOnce);
                    break;
                case ApprovalState.Denied:
                    inner.Decide(requested.ApprovalId, ApprovalDecision.Deny);
                    break;
                case ApprovalState.Expired:
                    inner.Expire(requested.ApprovalId);
                    break;
                default:
                    await session.StopAsync(Ct);
                    break;
            }
        }

        await stopClock.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => advancing);

        RuntimeEventAssert.FollowsContract(events);
        var resolved = Assert.Single(events.OfType<PermissionResolved>());
        var resolution = await broker.Resolutions[resolved.ApprovalId];
        Assert.Equal(expected, resolution.State);
        Assert.Equal(resolution.State, resolved.Outcome);
        Assert.Equal(resolution.State, inner.StateOf(resolved.ApprovalId));
        Assert.Same(
            expected == ApprovalState.Allowed ? ApprovalDecision.AllowOnce : ApprovalDecision.Deny,
            session.ReturnedDecisions["p1"]);
    }

    /// <summary>
    /// Fail closed: whatever the broker does wrong, the runtime is told deny, and the event
    /// sequence still keeps the contract. A broker that throws from <c>RequestAsync</c> never gets
    /// the request announced; the others are announced and resolved as Denied. A resolution that
    /// is not a valid pair is a fault too: a state of Allowed never allows without
    /// <c>AllowOnce</c>, and <c>AllowOnce</c> never allows without the Allowed state.
    /// </summary>
    [Theory]
    [InlineData(BrokerFault.ReturnsNullResolution, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.ReturnsNullDecision, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.ReturnsAllowedStateWithDeny, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.ReturnsAllowOnceWithDeniedState, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.ReturnsAllowOnceWithPendingState, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.ReturnsNullTask, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.Faults, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.Cancels, "PermissionResolved:Denied")]
    [InlineData(BrokerFault.Throws, null)]
    public async Task EveryBrokerFaultIsADenial(BrokerFault fault, string? resolved)
    {
        var broker = new FaultyBroker(fault);
        var time = new ManualTimeProvider();
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("one-approval"), time);
        await using var session = await runtime.StartAsync(Request(broker), Ct);

        var events = await PlayAsync(session, time);

        RuntimeEventAssert.FollowsContract(events);
        var described = events.Select(RuntimeEventAssert.Describe).ToList();
        if (resolved is null)
        {
            Assert.DoesNotContain("PermissionRequested", described);
        }
        else
        {
            Assert.Contains(resolved, described);
        }

        Assert.Contains("ToolCallFinished:Failed", described);
        Assert.Same(ApprovalDecision.Deny, session.ReturnedDecisions["p1"]);
    }

    [Fact]
    public async Task StopCancelsEveryPendingRequestBeforeTheSequenceEndsWithoutATerminalEvent()
    {
        var (session, broker, time) = await StartAsync("stop-with-pending-approvals");
        await using var owned = session;
        var events = new List<RuntimeEvent>();

        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            events.Add(runtimeEvent);
            if (broker.Pending.Count == 2)
            {
                await session.StopAsync(Ct);
                await session.StopAsync(Ct); // Idempotent.
            }
        }

        RuntimeEventAssert.FollowsContract(events);
        Assert.DoesNotContain(events, runtimeEvent => runtimeEvent is SessionCompleted or SessionFailed);
        Assert.Equal(2, events.OfType<PermissionResolved>().Count(resolved => resolved.Outcome == ApprovalState.Cancelled));
        Assert.All(events.OfType<PermissionRequested>(), requested => Assert.Equal(ApprovalState.Cancelled, broker.StateOf(requested.ApprovalId)));
        Assert.Empty(broker.Pending);
        Assert.All(session.ReturnedDecisions.Values, decision => Assert.Same(ApprovalDecision.Deny, decision));
        Assert.True(session.HasEnded);
        GC.KeepAlive(time);
    }

    /// <summary>
    /// A stop halts the script before it releases the pending request: the runner, parked on a
    /// waited approval with a text and a completion still to come, must not resume once the
    /// handler returns. After the stop (or dispose) the only event is the Cancelled resolution,
    /// then the sequence ends. Repeated because the regression it guards was a race.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopDuringAWaitedApprovalYieldsOnlyTheCancelledResolution(bool dispose)
    {
        for (var run = 0; run < 200; run++)
        {
            var (session, broker, _) = await StartAsync("stop-during-waited-approval");
            await using var owned = session;
            var events = new List<RuntimeEvent>();
            var afterStop = new List<string>();
            var stopped = false;

            await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
            {
                events.Add(runtimeEvent);
                if (stopped)
                {
                    afterStop.Add(RuntimeEventAssert.Describe(runtimeEvent));
                }
                else if (runtimeEvent is PermissionRequested)
                {
                    stopped = true;
                    if (dispose)
                    {
                        await session.DisposeAsync();
                    }
                    else
                    {
                        await session.StopAsync(Ct);
                    }
                }
            }

            Assert.Equal(["PermissionResolved:Cancelled"], afterStop);
            RuntimeEventAssert.FollowsContract(events);
            Assert.Same(ApprovalDecision.Deny, session.ReturnedDecisions["p1"]);
            Assert.Empty(broker.Pending);
            Assert.True(session.HasEnded);
        }
    }

    [Fact]
    public async Task DisposingCancelsPendingRequests()
    {
        var (session, broker, _) = await StartAsync("stop-with-pending-approvals");

        await using (var enumerator = session.Events.GetAsyncEnumerator(Ct))
        {
            var requested = 0;
            while (requested < 2 && await enumerator.MoveNextAsync())
            {
                requested += enumerator.Current is PermissionRequested ? 1 : 0;
            }

            Assert.Equal(2, broker.Pending.Count);

            await session.DisposeAsync();

            var rest = new List<RuntimeEvent>();
            while (await enumerator.MoveNextAsync())
            {
                rest.Add(enumerator.Current);
            }

            Assert.Equal(["PermissionResolved:Cancelled", "PermissionResolved:Cancelled"], rest.Select(RuntimeEventAssert.Describe));
        }

        Assert.Empty(broker.Pending);
    }

    [Fact]
    public async Task ADecisionAfterTheSessionStoppedIsIgnoredAndStillDenied()
    {
        var (session, broker, _) = await StartAsync("stop-with-pending-approvals");
        await using var owned = session;
        var requested = new List<ApprovalId>();

        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            if (runtimeEvent is PermissionRequested request)
            {
                requested.Add(request.ApprovalId);
            }

            if (requested.Count == 2 && runtimeEvent is PermissionRequested)
            {
                await session.StopAsync(Ct);
            }
        }

        broker.Decide(requested[0], ApprovalDecision.AllowOnce);

        Assert.Equal(ApprovalState.Cancelled, broker.StateOf(requested[0]));
        Assert.Same(ApprovalDecision.Deny, session.ReturnedDecisions["p1"]);
    }

    /// <summary>
    /// Timing is controlled by the injected clock: a delayed event does not arrive until the clock
    /// reaches its delay, and every event is stamped with the clock's time. Nothing sleeps.
    /// </summary>
    [Fact]
    public async Task EventsWaitForTheInjectedClockAndCarryItsTime()
    {
        var scenario = ScenarioCatalog.Load("plain-completion");
        var (session, _, time) = await StartAsync(scenario);
        await using var owned = session;
        var start = time.GetUtcNow();

        await using var events = session.Events.GetAsyncEnumerator(Ct);

        // The first two steps have no delay; the third waits 250 ms on the clock.
        Assert.True(await events.MoveNextAsync());
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(start, events.Current.Timestamp);

        var firstDelay = TimeSpan.FromMilliseconds(scenario.Steps[2].DelayMs);
        Assert.True(firstDelay > TimeSpan.Zero);

        await time.WhenTimerArmedAsync(Ct);
        var next = events.MoveNextAsync().AsTask();
        time.Advance(firstDelay - TimeSpan.FromMilliseconds(1));
        Assert.False(next.IsCompleted);

        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(await next);
        Assert.Equal(start + firstDelay, events.Current.Timestamp);

        // Each later event is stamped with the sum of the delays before it.
        var elapsed = firstDelay;
        for (var step = 3; step < scenario.Steps.Count; step++)
        {
            var delay = TimeSpan.FromMilliseconds(scenario.Steps[step].DelayMs);
            if (delay > TimeSpan.Zero)
            {
                await time.AdvanceToNextTimerAsync(Ct);
                elapsed += delay;
            }

            Assert.True(await events.MoveNextAsync());
            Assert.Equal(start + elapsed, events.Current.Timestamp);
        }

        Assert.False(await events.MoveNextAsync());
    }

    [Fact]
    public async Task AwaitingInputWaitsForSendAndSendAfterTheEndIsRefused()
    {
        var (session, _, time) = await StartAsync("awaiting-input");
        await using var owned = session;

        var events = await PlayAsync(session, time, onAwaitingInput: () => session.SendAsync("Add tests", Ct));

        Assert.Equal(["Add tests"], session.ReceivedInput);
        Assert.IsType<SessionCompleted>(events[^1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync("after the end", Ct));
    }

    [Fact]
    public async Task SendDuringATurnIsRefusedWithoutSteering()
    {
        var (session, _, _) = await StartAsync("hang");
        await using var owned = session;

        await using var events = session.Events.GetAsyncEnumerator(Ct);
        Assert.True(await events.MoveNextAsync());

        await Assert.ThrowsAsync<NotSupportedException>(() => session.SendAsync("steer", Ct));
        Assert.Empty(session.ReceivedInput);
    }

    [Fact]
    public async Task EventsCanBeEnumeratedOnce()
    {
        var (session, _, time) = await StartAsync("plain-completion");
        await using var owned = session;

        await PlayAsync(session, time);

        Assert.Throws<InvalidOperationException>(() => session.Events.GetAsyncEnumerator(Ct));
    }

    [Fact]
    public async Task StartValidatesTheRequestBeforeStartingAnything()
    {
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("plain-completion"));
        var broker = new FakeApprovalBroker();

        await Assert.ThrowsAsync<ArgumentException>(() => runtime.StartAsync(
            new SessionStartRequest { WorkingDirectory = "relative/dir", ApprovalBroker = broker, Prompt = "p" }, Ct));
        await Assert.ThrowsAsync<NotSupportedException>(() => runtime.StartAsync(Request(broker) with { Model = "gpt-x" }, Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.StartAsync(Request(broker), new CancellationToken(canceled: true)));
        Assert.False(runtime.Capabilities.ModelSelection);
        Assert.False(runtime.Capabilities.Steering);
        Assert.False(runtime.Capabilities.ProcessIds);
        Assert.DoesNotContain(PermissionKind.Unknown, runtime.Capabilities.VerifiedPermissionKinds);
    }

    private static Task<(FakeRuntimeSession Session, FakeApprovalBroker Broker, ManualTimeProvider Time)> StartAsync(string name) =>
        StartAsync(ScenarioCatalog.Load(name));

    private static async Task<(FakeRuntimeSession Session, FakeApprovalBroker Broker, ManualTimeProvider Time)> StartAsync(Scenario scenario)
    {
        var broker = new FakeApprovalBroker();
        var time = new ManualTimeProvider();
        var session = await new FakeSessionRuntime(scenario, time).StartAsync(Request(broker), Ct);
        return (session, broker, time);
    }

    /// <summary>Reads every event, moving the clock to each timer, and reacting as asked.</summary>
    private static async Task<List<RuntimeEvent>> PlayAsync(
        FakeRuntimeSession session,
        ManualTimeProvider time,
        Action<PermissionRequested>? onRequested = null,
        Func<Task>? onAwaitingInput = null)
    {
        using var stopClock = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var advancing = KeepAdvancingAsync(time, stopClock.Token);
        var events = new List<RuntimeEvent>();

        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            events.Add(runtimeEvent);
            if (runtimeEvent is PermissionRequested requested)
            {
                onRequested?.Invoke(requested);
            }
            else if (runtimeEvent is AwaitingInput && onAwaitingInput is not null)
            {
                await onAwaitingInput();
            }
        }

        await stopClock.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => advancing);
        return events;
    }

    private static async Task KeepAdvancingAsync(ManualTimeProvider time, CancellationToken ct)
    {
        while (true)
        {
            await time.AdvanceToNextTimerAsync(ct);
        }
    }

    public enum BrokerFault
    {
        ReturnsNullResolution,
        ReturnsNullDecision,
        ReturnsAllowedStateWithDeny,
        ReturnsAllowOnceWithDeniedState,
        ReturnsAllowOnceWithPendingState,
        ReturnsNullTask,
        Faults,
        Cancels,
        Throws,
    }

    /// <summary>Passes every call to a <see cref="FakeApprovalBroker"/> and keeps each request's task.</summary>
    private sealed class RecordingBroker(FakeApprovalBroker inner) : IApprovalBroker
    {
        public System.Collections.Concurrent.ConcurrentDictionary<ApprovalId, Task<ApprovalResolution>> Resolutions { get; } = new();

        public IReadOnlyList<ApprovalRequest> Pending => inner.Pending;

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            var task = inner.RequestAsync(request, ct);
            Resolutions[request.Id] = task;
            return task;
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => inner.Decide(id, decision);
    }

    /// <summary>A broker that breaks its contract in one way, to show the fake still fails closed.</summary>
    private sealed class FaultyBroker(BrokerFault fault) : IApprovalBroker
    {
        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct) => fault switch
        {
            BrokerFault.ReturnsNullResolution => Task.FromResult<ApprovalResolution>(null!),
            BrokerFault.ReturnsNullDecision => Task.FromResult(new ApprovalResolution(null!, ApprovalState.Allowed)),
            BrokerFault.ReturnsAllowedStateWithDeny => Task.FromResult(new ApprovalResolution(ApprovalDecision.Deny, ApprovalState.Allowed)),
            BrokerFault.ReturnsAllowOnceWithDeniedState => Task.FromResult(new ApprovalResolution(ApprovalDecision.AllowOnce, ApprovalState.Denied)),
            BrokerFault.ReturnsAllowOnceWithPendingState => Task.FromResult(new ApprovalResolution(ApprovalDecision.AllowOnce, ApprovalState.Pending)),
            BrokerFault.ReturnsNullTask => null!,
            BrokerFault.Faults => Task.FromException<ApprovalResolution>(new InvalidOperationException("broker fault")),
            BrokerFault.Cancels => Task.FromCanceled<ApprovalResolution>(new CancellationToken(canceled: true)),
            _ => throw new InvalidOperationException("broker fault"),
        };

        public void Decide(ApprovalId id, ApprovalDecision decision)
        {
        }
    }
}

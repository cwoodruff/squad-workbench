using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-026: stop ends the whole process tree, reports Stopped only when every recorded process is
/// gone, is safe twice and during startup. Uses the fake agent: a parent and a child process.
/// </summary>
public sealed class SessionStopperTests : IDisposable
{
    private static readonly SessionStopperOptions Quick = new()
    {
        Grace = TimeSpan.FromMilliseconds(300),
        ConfirmTimeout = TimeSpan.FromSeconds(3),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    private readonly JournalTestRoot _root = new();

    private readonly ManualTimeProvider _time = new();

    private readonly List<IAsyncDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (var item in _cleanup)
        {
            item.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        _root.Dispose();
    }

    [Fact]
    public async Task StopEndsTheParentAndTheChildAndReportsStoppedOnlyAfterwards()
    {
        var (session, runtimeSession, agent) = await StartRunningAsync();
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        await stopper.StopAsync(session, runtimeSession, null, null, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, session.Status);
        Assert.Equal(ExitReason.StoppedByUser, session.ExitReason);
        Assert.All(agent.ProcessIds, pid => Assert.Null(new SystemProcessTable().Capture(pid)));
        Assert.All(agent.ProcessIds, pid => Assert.Null(new SystemProcessTable().Capture(pid)));
    }

    [Fact]
    public async Task ARuntimeThatIgnoresTheStopRequestStillLosesItsProcessesAfterTheGracePeriod()
    {
        var (session, runtimeSession, agent) = await StartRunningAsync();
        var stubborn = new StubbornRuntimeSession(runtimeSession);
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        await stopper.StopAsync(session, stubborn, null, null, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, session.Status);
        Assert.All(agent.ProcessIds, pid => Assert.Null(new SystemProcessTable().Capture(pid)));
    }

    [Fact]
    public async Task AChildLeftBehindByAnEndedParentIsStillEndedBecauseItsIdIsRecorded()
    {
        var (session, runtimeSession, agent) = await StartRunningAsync();
        var records = agent.ProcessIds.Select(pid => new SystemProcessTable().Capture(pid)!).ToList();
        await agent.KillAgentOnlyAsync();
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        await stopper.StopAsync(session, new StubbornRuntimeSession(runtimeSession, []), records, null, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, session.Status);
        Assert.All(records, record => Assert.False(new SystemProcessTable().IsAlive(record)));
    }

    [Fact]
    public async Task ASessionNeverReportsStoppedWhileARecordedProcessIsAlive()
    {
        var (session, runtimeSession, agent) = await StartRunningAsync();
        var table = new UnkillableTable(new SystemProcessTable());
        var stopper = new SessionStopper(table, Quick with { ConfirmTimeout = TimeSpan.FromMilliseconds(200) });
        var seen = new List<SessionStatus>();
        session.StatusChanged += (_, change) => seen.Add(change.To);

        var failure = await Assert.ThrowsAsync<SessionStopException>(
            () => stopper.StopAsync(session, new StubbornRuntimeSession(runtimeSession), null, null, TestContext.Current.CancellationToken));

        Assert.Equal(SessionStatus.Stopping, session.Status);
        Assert.DoesNotContain(SessionStatus.Stopped, seen);
        Assert.Contains(agent.AgentId.ToString(System.Globalization.CultureInfo.InvariantCulture), failure.Message, StringComparison.Ordinal);

        // Once the processes can be ended, a second stop finishes the job.
        table.Unkillable = false;
        await stopper.StopAsync(session, new StubbornRuntimeSession(runtimeSession), null, null, TestContext.Current.CancellationToken);
        Assert.Equal(SessionStatus.Stopped, session.Status);
        Assert.All(agent.ProcessIds, pid => Assert.Null(new SystemProcessTable().Capture(pid)));
    }

    [Fact]
    public async Task StopTwiceAtOnceSharesOneStopAndStopAfterStoppedChangesNothing()
    {
        var (session, runtimeSession, _) = await StartRunningAsync();
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);
        var changes = new List<SessionStatus>();
        session.StatusChanged += (_, change) => changes.Add(change.To);

        var first = stopper.StopAsync(session, runtimeSession, null, null, TestContext.Current.CancellationToken);
        var second = stopper.StopAsync(session, runtimeSession, null, null, TestContext.Current.CancellationToken);
        await Task.WhenAll(first, second);
        await stopper.StopAsync(session, runtimeSession, null, null, TestContext.Current.CancellationToken);

        Assert.Equal([SessionStatus.Stopping, SessionStatus.Stopped], changes);
    }

    [Fact]
    public async Task StopDuringStartingFailsTheSessionWithStoppedBeforeStartAndLeavesNoProcess()
    {
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), _time);
        var session = NewSession();
        using var startCts = new CancellationTokenSource();
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        var starting = runtime.StartAsync(Request(), startCts.Token);
        await startCts.CancelAsync();
        await stopper.StopAsync(session, null, null, null, TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        Assert.Equal(SessionStatus.Failed, session.Status);
        Assert.Equal(ExitReason.StoppedBeforeStart, session.ExitReason);
    }

    [Fact]
    public async Task AStartThatReturnsAnywayIsStoppedAsARunningSession()
    {
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), _time);
        var runtimeSession = await runtime.StartAsync(Request(), TestContext.Current.CancellationToken);
        _cleanup.Add(runtimeSession);
        var session = NewSession();
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        await stopper.StopAsync(session, runtimeSession, null, null, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, session.Status);
        Assert.All(runtimeSession.AgentProcess!.ProcessIds, pid => Assert.Null(new SystemProcessTable().Capture(pid)));
    }

    [Fact]
    public async Task StateChangesAreJournaled()
    {
        var (session, runtimeSession, _) = await StartRunningAsync();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(session.Id));
        var stopper = new SessionStopper(new SystemProcessTable(), Quick);

        await stopper.StopAsync(session, runtimeSession, null, writer, TestContext.Current.CancellationToken);

        Assert.Equal([SessionStatus.Stopping, SessionStatus.Stopped], _root.Journal.Read(session.Id).StateChanges.Select(change => change.To));
    }

    private static SessionStartRequest Request() =>
        new() { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = new FakeApprovalBroker(), Prompt = "p" };

    private Session NewSession() => new(SessionId.New(), Path.GetTempPath(), "p", _time);

    private async Task<(Session Session, FakeRuntimeSession Runtime, FakeAgentProcess Agent)> StartRunningAsync()
    {
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), _time);
        var runtimeSession = await runtime.StartAsync(Request(), TestContext.Current.CancellationToken);
        _cleanup.Add(runtimeSession);
        var session = NewSession();
        session.TransitionTo(SessionStatus.Running);
        return (session, runtimeSession, runtimeSession.AgentProcess!);
    }

    /// <summary>A runtime session whose stop does nothing, so only the host's kill can end the processes.</summary>
    private sealed class StubbornRuntimeSession(IRuntimeSession inner, IReadOnlyCollection<int>? processIds = null) : IRuntimeSession
    {
        public string SessionId => inner.SessionId;

        public IAsyncEnumerable<RuntimeEvent> Events => inner.Events;

        public IReadOnlyCollection<int> ProcessIds { get; } = processIds ?? inner.ProcessIds;

        public AgentResolution Agent => inner.Agent;

        public Task SendAsync(string input, CancellationToken ct) => inner.SendAsync(input, ct);

        public Task StopAsync(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>A process table whose kill can be made to fail, to prove Stopped is never reported early.</summary>
    private sealed class UnkillableTable(IProcessTable inner) : IProcessTable
    {
        public bool Unkillable { get; set; } = true;

        public ProcessRecord? Capture(int pid) => inner.Capture(pid);

        public bool IsAlive(ProcessRecord record) => inner.IsAlive(record);

        public void KillTree(ProcessRecord record)
        {
            if (!Unkillable)
            {
                inner.KillTree(record);
            }
        }
    }
}

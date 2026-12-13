using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Fakes;

/// <summary>
/// The WB-013 helpers catch what they claim to catch: each assertion fails on a realistic
/// regression, the scenario loader rejects a broken script, and the manual clock fires timers
/// only when moved.
/// </summary>
public sealed class TestSupportTests
{
    private static readonly DateTimeOffset At = ManualTimeProvider.DefaultStart;

    // ---- RuntimeEventAssert ---------------------------------------------------------------

    [Fact]
    public void ContractCheckAcceptsAWellOrderedSession()
    {
        var id = ApprovalId.New();
        RuntimeEvent[] events =
        [
            Tool(1, "t1"),
            Requested(2, id),
            Resolved(3, id, ApprovalState.Allowed),
            new ToolCallFinished { Sequence = 4, Timestamp = At, ToolCallId = "t1", Succeeded = true },
            new SessionCompleted { Sequence = 5, Timestamp = At },
        ];

        Assert.Empty(RuntimeEventAssert.ContractViolations(events));
    }

    [Theory]
    [InlineData("sequence")]
    [InlineData("finished before it started")]
    [InlineData("never resolved")]
    [InlineData("resolved after the terminal event")]
    [InlineData("resolved twice")]
    [InlineData("without a request")]
    [InlineData("as Pending")]
    [InlineData("two terminal events")]
    public void ContractCheckReportsEachBrokenRule(string broken)
    {
        var id = ApprovalId.New();
        (string Expected, RuntimeEvent[] Events) sample = broken switch
        {
            "sequence" => ("sequence 3, expected 2", [Tool(1, "t1"), Tool(3, "t2")]),
            "finished before it started" => (
                "finished before it started",
                [new ToolCallFinished { Sequence = 1, Timestamp = At, ToolCallId = "t1", Succeeded = true }]),
            "never resolved" => ("never resolved", [Requested(1, id), new SessionCompleted { Sequence = 2, Timestamp = At }]),
            "resolved after the terminal event" => (
                "comes after the terminal event",
                [Requested(1, id), new SessionFailed { Sequence = 2, Timestamp = At, Reason = "x" }, Resolved(3, id, ApprovalState.Cancelled)]),
            "resolved twice" => ("resolved twice", [Requested(1, id), Resolved(2, id, ApprovalState.Denied), Resolved(3, id, ApprovalState.Denied)]),
            "without a request" => ("without a request", [Resolved(1, id, ApprovalState.Denied)]),
            "as Pending" => ("resolved as Pending", [Requested(1, id), Resolved(2, id, ApprovalState.Pending)]),
            "two terminal events" => (
                "comes after the terminal event",
                [new SessionCompleted { Sequence = 1, Timestamp = At }, new SessionCompleted { Sequence = 2, Timestamp = At }]),
            _ => throw new ArgumentOutOfRangeException(nameof(broken)),
        };

        var violations = RuntimeEventAssert.ContractViolations(sample.Events);

        Assert.Contains(violations, violation => violation.Contains(sample.Expected, StringComparison.Ordinal));
    }

    // ---- SessionStateTracker --------------------------------------------------------------

    [Fact]
    public void TrackerLeavesAwaitingApprovalOnlyWhenTheLastPendingRequestIsResolved()
    {
        var (first, second) = (ApprovalId.New(), ApprovalId.New());
        var tracker = new SessionStateTracker();

        tracker.Apply(Requested(1, first));
        tracker.Apply(Requested(2, second));
        tracker.Apply(Resolved(3, first, ApprovalState.Allowed));
        Assert.Equal(SessionStatus.AwaitingApproval, tracker.Current);

        tracker.Apply(Resolved(4, second, ApprovalState.Denied));
        Assert.Equal(SessionStatus.Running, tracker.Current);
        Assert.Equal([SessionStatus.Running, SessionStatus.AwaitingApproval, SessionStatus.Running], tracker.States);
        Assert.IsType<PermissionResolved>(tracker.Transitions[^1].Cause);
    }

    [Fact]
    public void TrackerRejectsTransitionsThatAreNotSpecEdges()
    {
        var tracker = new SessionStateTracker();
        tracker.Apply(new SessionCompleted { Sequence = 1, Timestamp = At });

        Assert.Throws<InvalidOperationException>(tracker.BeginStop);
        Assert.Throws<InvalidOperationException>(tracker.UserInput);
        Assert.False(SessionStateTracker.IsEdge(SessionStatus.AwaitingInput, SessionStatus.Completed));
        Assert.True(SessionStateTracker.IsEdge(SessionStatus.AwaitingApproval, SessionStatus.Failed));
    }

    [Fact]
    public void TrackerIgnoresAnAlwaysDeniedRequest()
    {
        var id = ApprovalId.New();
        var tracker = new SessionStateTracker();

        tracker.Apply(new PermissionRequested { Sequence = 1, Timestamp = At, ApprovalId = id, Kind = PermissionKind.Unknown });

        Assert.Equal(SessionStatus.Running, tracker.Current);
        Assert.Equal(0, tracker.PendingApprovals);
    }

    // ---- ScenarioCatalog ------------------------------------------------------------------

    [Theory]
    [InlineData("""{ "name": "x", "steps": [{ "do": "complete" }, { "do": "notice" }] }""", "only the last step")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "notice" }] }""", "the last step must be")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "toolFinished", "toolCallId": "t1" }, { "do": "complete" }] }""", "finishes before it starts")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "permission", "approval": "p", "kind": "shell" }, { "do": "permission", "approval": "p", "kind": "url" }, { "do": "hang" }] }""", "raised twice")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "permission", "approval": "p" }, { "do": "hang" }] }""", "kind is required")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "complete", "delay": 5 }] }""", "not valid JSON for the scenario schema")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "explode" }] }""", "not valid JSON for the scenario schema")]
    [InlineData("""{ "name": "x", "steps": [{ "do": "complete" }], "run": { "decisions": [{ "approval": "p9", "decision": "allow" }] } }""", "not raised by any step")]
    public void ScenarioLoaderRejectsABrokenScript(string json, string expected)
    {
        var error = Assert.Throws<InvalidDataException>(() => ScenarioCatalog.Parse(json));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    // ---- ManualTimeProvider ---------------------------------------------------------------

    [Fact]
    public async Task ADelayCompletesOnlyWhenTheClockReachesIt()
    {
        var time = new ManualTimeProvider();
        var delay = Task.Delay(TimeSpan.FromSeconds(10), time, TestContext.Current.CancellationToken);

        Assert.Equal(1, time.ArmedTimerCount);
        time.Advance(TimeSpan.FromSeconds(9));
        Assert.False(delay.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(1));
        await delay;
        Assert.Equal(ManualTimeProvider.DefaultStart.AddSeconds(10), time.GetUtcNow());
        Assert.Equal(0, time.ArmedTimerCount);
    }

    [Fact]
    public void APeriodicTimerFiresOncePerPeriodAndStopsWhenDisposed()
    {
        var time = new ManualTimeProvider();
        var fired = 0;
        var timer = time.CreateTimer(_ => fired++, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, fired);

        timer.Dispose();
        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, fired);
    }

    private static ToolCallStarted Tool(long sequence, string id) =>
        new() { Sequence = sequence, Timestamp = At, ToolCallId = id, ToolName = "bash" };

    private static PermissionRequested Requested(long sequence, ApprovalId id) =>
        new() { Sequence = sequence, Timestamp = At, ApprovalId = id, Kind = PermissionKind.Shell };

    private static PermissionResolved Resolved(long sequence, ApprovalId id, ApprovalState outcome) =>
        new() { Sequence = sequence, Timestamp = At, ApprovalId = id, Outcome = outcome };
}

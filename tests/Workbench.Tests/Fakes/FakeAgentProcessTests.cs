using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Fakes;

/// <summary>
/// WB-013 acceptance criterion 2: the fake agent process and its child are both gone after a stop,
/// on every system CI runs (macOS, Windows, Ubuntu). The processes are real; only processes these
/// tests started are signalled, never by name.
/// </summary>
/// <remarks>
/// "Gone" is proved two ways: each process has exited, and the agent's standard output, which the
/// child inherited, has reached end of file, which happens only once no process holds it open.
/// Waits are bounded by <see cref="FakeAgentProcess.Bound"/>, an upper limit and not a sleep.
/// </remarks>
public sealed class FakeAgentProcessTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StoppingASessionEndsTheFakeAgentAndItsChild()
    {
        var runtime = new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), new ManualTimeProvider());
        await using var session = await runtime.StartAsync(
            new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = new FakeApprovalBroker(), Prompt = "p" },
            Ct);
        var agent = session.AgentProcess!;

        // Both are running, and the session reports both ids.
        Assert.True(runtime.Capabilities.ProcessIds);
        Assert.Equal([agent.AgentId, agent.ChildId], session.ProcessIds);
        Assert.NotEqual(agent.AgentId, agent.ChildId);
        Assert.False(agent.AgentHasExited);
        Assert.False(agent.ChildHasExited);
        Assert.False(agent.BothEnded.IsCompleted);

        await session.StopAsync(Ct);

        Assert.True(agent.AgentHasExited, $"Agent {agent.AgentId} is still running after the stop.");
        Assert.True(agent.ChildHasExited, $"Child {agent.ChildId} is still running after the stop.");
        Assert.True(agent.BothEnded.IsCompletedSuccessfully, "A process still holds the agent's output open after the stop.");
        Assert.True(session.HasEnded);
    }

    [Fact]
    public async Task ATreeKillEndsTheAgentAndItsChild()
    {
        await using var agent = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, Ct);

        Assert.False(agent.ChildHasExited);

        await agent.KillTreeAsync();

        Assert.True(agent.AgentHasExited);
        Assert.True(agent.ChildHasExited);
        Assert.True(agent.BothEnded.IsCompletedSuccessfully);
    }

    /// <summary>
    /// Control: ending the agent alone leaves its child running and the output pipe open, so the
    /// checks above would see a child that a stop missed. The child is then ended through the
    /// handle opened when the agent reported it.
    /// </summary>
    [Fact]
    public async Task KillingOnlyTheAgentLeavesTheChildRunningAndIsDetected()
    {
        await using var agent = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, Ct);

        await agent.KillAgentOnlyAsync();

        Assert.True(agent.AgentHasExited);
        Assert.False(agent.ChildHasExited, "The child ended with the agent, so this control cannot detect a missed child.");

        // Give the pipe a bounded chance to close, so its staying open is evidence and not timing.
        await Task.WhenAny(agent.BothEnded, Task.Delay(TimeSpan.FromMilliseconds(500), Ct));
        Assert.False(agent.BothEnded.IsCompleted, "The output pipe closed while the child still holds it.");

        await agent.KillOrphanedChildAsync();

        Assert.True(agent.ChildHasExited);
        Assert.True(agent.BothEnded.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task TheSessionFailingAlsoEndsTheProcessTree()
    {
        var scenario = ScenarioCatalog.Parse("""
            {
              "name": "agent-process-failure",
              "agentProcess": true,
              "steps": [
                { "do": "permission", "approval": "p1", "kind": "shell", "command": "make", "wait": false },
                { "do": "fail", "reason": "The runtime crashed." }
              ]
            }
            """);
        var broker = new FakeApprovalBroker();
        await using var session = await new FakeSessionRuntime(scenario, new ManualTimeProvider()).StartAsync(
            new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = broker, Prompt = "p" },
            Ct);
        var agent = session.AgentProcess!;

        var events = new List<RuntimeEvent>();
        await foreach (var runtimeEvent in session.Events.WithCancellation(Ct))
        {
            events.Add(runtimeEvent);
        }

        RuntimeEventAssert.FollowsContract(events);
        Assert.IsType<SessionFailed>(events[^1]);
        Assert.True(agent.AgentHasExited && agent.ChildHasExited && agent.BothEnded.IsCompletedSuccessfully);
        Assert.Same(ApprovalDecision.Deny, session.ReturnedDecisions["p1"]);
    }
}

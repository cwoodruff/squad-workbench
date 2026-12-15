using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class OptionsTests
{
    private static readonly Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> Mine =
        (_, _) => Task.FromResult(PermissionDecision.Reject("mine"));

    private static SessionConfig Configure(Action<SessionEvent> onEvent, SessionConfig? config = null, string? agent = null)
    {
        var options = CopilotAgentOptions.Create("/work", agent, Mine, onEvent, () => [], () => { });
        config ??= new SessionConfig();
        options.ConfigureSession!(config);
        return config;
    }

    [Fact]
    public void TheSessionConfigurationListsTheGitHubMcpServerAsDisabled()
    {
        var config = Configure(_ => { });

        Assert.Contains("github-mcp-server", config.DisabledMcpServers!);
    }

    [Fact]
    public void TheAdaptersPermissionHandlerReplacesSquadsApproveAllForANewAndAResumedSession()
    {
        // Squad's own handler is already on the config when ConfigureSession runs (spike B recorded this).
        Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> squadApproveAll =
            (_, _) => Task.FromResult(PermissionDecision.ApproveOnce());

        foreach (var kind in new[] { "new", "resumed" })
        {
            var config = new SessionConfig { OnPermissionRequest = squadApproveAll };
            if (kind == "resumed")
            {
                config.SessionId = "resumed-session";
            }

            Configure(_ => { }, config);

            Assert.Same(Mine, config.OnPermissionRequest);
            Assert.NotSame(squadApproveAll, config.OnPermissionRequest);
        }
    }

    [Fact]
    public void SquadsOwnEventHandlerStillRunsAfterTheAdaptersHandler()
    {
        var order = new List<string>();
        var config = new SessionConfig { OnEvent = _ => order.Add("squad") };
        Configure(_ => order.Add("adapter"), config);

        config.OnEvent!(SessionEvent.FromJson("""{"type":"x","id":"00000000-0000-0000-0000-000000000001","timestamp":"2026-12-13T04:38:02.58+00:00","data":{}}"""));

        Assert.Equal(["adapter", "squad"], order);
    }

    [Fact]
    public void ARequestedAgentIsPassedToTheSession()
    {
        Assert.Equal("ripley", Configure(_ => { }, agent: "ripley").Agent);
    }

    [Fact]
    public void NoRequestedAgentLeavesSquadsChoiceAlone()
    {
        var config = new SessionConfig { Agent = "Squad" };

        Configure(_ => { }, config);

        Assert.Equal("Squad", config.Agent);
    }
}

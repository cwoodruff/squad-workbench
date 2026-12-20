using System.Diagnostics;
using Workbench.Core.Processes;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="ProcessTree.Kill"/> ends a whole tree. On macOS it does so without SIGSTOP, which
/// could get every process in our group a SIGHUP from the kernel (#233).
/// </summary>
public sealed class ProcessTreeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheAgentAndItsChildAreBothEnded()
    {
        await using var fake = await FakeAgentProcess.StartAsync(FakeAgentProcess.DefaultLifetime, Ct);
        using (var agent = Process.GetProcessById(fake.AgentId))
        {
            ProcessTree.Kill(agent);
        }

        var deadline = Stopwatch.StartNew();
        while (!(fake.AgentHasExited && fake.ChildHasExited) && deadline.Elapsed < FakeAgentProcess.Bound)
        {
            await Task.Delay(20, Ct);
        }

        Assert.True(fake.AgentHasExited, "the agent outlived the tree kill");
        Assert.True(fake.ChildHasExited, "the child outlived the tree kill");
    }

    [Fact]
    public void ThisProcessIsRefused()
    {
        using var self = Process.GetCurrentProcess();

        Assert.Throws<InvalidOperationException>(() => ProcessTree.Kill(self));
    }
}

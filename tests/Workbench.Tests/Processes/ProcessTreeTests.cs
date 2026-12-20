using System.ComponentModel;
using System.Diagnostics;
using Workbench.Core.Processes;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="ProcessTree.Kill(Process)"/> ends a whole tree. On macOS it does so without SIGSTOP,
/// which could get every process in our group a SIGHUP from the kernel (#233).
/// </summary>
/// <remarks>
/// The refusals and filters of the macOS walk are tested through <see cref="ProcessTree.ISystem"/>
/// with <see cref="FakeSystem"/>, which records what would be read and signalled and sends nothing.
/// Those tests run on every system. A refusal of pid 0 or below must never be tried against real
/// signals: without it, <c>kill</c> would reach every process the user may signal.
/// </remarks>
public sealed class ProcessTreeTests
{
    private const int Self = 10;
    private const int Parent = 20;
    private const int Grandparent = 30;
    private const int Root = 100;
    private const int Eperm = 1;
    private const int Esrch = 3;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Real processes -------------------------------------------------------------------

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

    /// <summary>
    /// A child asked to end the tree of its parent <c>sh</c> is refused, as .NET's own tree kill
    /// refuses a tree that contains the caller, and the shell survives. The child is the journal
    /// writer's <c>kill-tree</c> mode.
    /// </summary>
    [Fact]
    public async Task AChildAskedToEndItsParentShellsTreeIsRefusedAndTheShellSurvives()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Needs /bin/sh; Windows has no ancestor case to compare against .NET's refusal here.");

        var helper = Path.Combine(AppContext.BaseDirectory, "Workbench.JournalWriter");
        Assert.True(File.Exists(helper), $"The journal writer is missing at {helper}: build Workbench.sln first.");

        var startInfo = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("-c");
        startInfo.ArgumentList.Add("\"$0\" kill-tree \"$$\"; sleep 30");
        startInfo.ArgumentList.Add(helper);

        using var shell = Process.Start(startInfo) ?? throw new InvalidOperationException("sh did not start.");
        try
        {
            var answer = await shell.StandardOutput.ReadLineAsync(Ct).AsTask().WaitAsync(FakeAgentProcess.Bound, Ct);

            Assert.Equal("refused", answer);
            Assert.False(shell.WaitForExit(500), $"the shell exited with {(shell.HasExited ? shell.ExitCode : 0)}: the child ended its parent's tree");
        }
        finally
        {
            if (!shell.HasExited)
            {
                ProcessTree.Kill(shell);
            }

            await shell.WaitForExitAsync(CancellationToken.None).WaitAsync(FakeAgentProcess.Bound, CancellationToken.None);
        }
    }

    // ---- Refusals, through the seam -------------------------------------------------------

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void ARootOfZeroOrBelowIsRefusedBeforeAnythingIsReadOrSignalled(int root)
    {
        var system = FakeSystem.Standard();

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(root, () => false, system));

        Assert.Contains($"Process {root} cannot be ended as a tree.", refusal.Message, StringComparison.Ordinal);
        Assert.Empty(system.Killed);
        Assert.Empty(system.ChildrenRead);
    }

    [Fact]
    public void ThisProcessIsRefusedThroughTheSeam()
    {
        var system = FakeSystem.Standard();

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(Self, () => false, system));

        Assert.Equal("This process cannot be ended as a tree.", refusal.Message);
        Assert.Empty(system.Killed);
        Assert.Empty(system.ChildrenRead);
    }

    [Theory]
    [InlineData(Parent)]
    [InlineData(Grandparent)]
    [InlineData(ProcessTree.Launchd)]
    public void EveryAncestorUpToLaunchdIsRefused(int ancestor)
    {
        var system = FakeSystem.Standard();

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(ancestor, () => false, system));

        Assert.Equal($"Process {ancestor} cannot be ended as a tree: it contains this process.", refusal.Message);
        Assert.Empty(system.Killed);
        Assert.Empty(system.ChildrenRead);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AChainOfParentsThatCannotBeReadIsRefused(int unreadable)
    {
        var system = FakeSystem.Standard();
        system.Parents[Parent] = unreadable;

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(Root, () => false, system));

        Assert.Equal($"The parents of this process cannot be read past {Parent}, so no tree is ended.", refusal.Message);
        Assert.Empty(system.Killed);
    }

    [Fact]
    public void AChainOfParentsThatLoopsIsRefused()
    {
        var system = FakeSystem.Standard();
        system.Parents[Grandparent] = Parent;

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(Root, () => false, system));

        Assert.Equal($"The parents of this process cannot be read past {Grandparent}, so no tree is ended.", refusal.Message);
        Assert.Empty(system.Killed);
    }

    [Fact]
    public void AChainOfParentsLongerThanTheLimitIsRefused()
    {
        var system = new FakeSystem();
        for (var pid = Self; pid < Self + ProcessTree.MaxAncestors + 1; pid++)
        {
            system.Parents[pid] = pid + 1;
        }

        var refusal = Assert.Throws<InvalidOperationException>(() => ProcessTree.KillWithoutStop(5, () => false, system));

        Assert.Equal("The parents of this process cannot be read to launchd, so no tree is ended.", refusal.Message);
        Assert.Empty(system.Killed);
    }

    [Fact]
    public void ARootOutsideTheChainOfParentsIsNotRefused()
    {
        var system = FakeSystem.Standard();

        ProcessTree.RefuseUnsafeRoot(Root, system);

        Assert.False(ProcessTree.IsAncestorOfSelf(Root, system));
    }

    // ---- Walk and signal filters, through the seam ----------------------------------------

    [Fact]
    public void TheWalkNeverFollowsZeroNegativeOrThisProcess()
    {
        var system = FakeSystem.Standard();
        system.Children[Root] = [0, -1, Self, 500];
        system.Children[0] = [700];
        system.Children[-1] = [800];
        system.Children[Self] = [900];

        var descendants = ProcessTree.Descendants(Root, system);

        Assert.Equal([500], descendants);
        Assert.Equal([Root, 500], system.ChildrenRead);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(Self)]
    public void SendKillNeverSignalsZeroNegativeOrThisProcess(int pid)
    {
        var system = FakeSystem.Standard();

        Assert.Equal(0, ProcessTree.SendKill(pid, system));

        Assert.Empty(system.Killed);
    }

    [Fact]
    public void SendKillSignalsAnyOtherProcess()
    {
        var system = FakeSystem.Standard();

        Assert.Equal(0, ProcessTree.SendKill(500, system));

        Assert.Equal([500], system.Killed);
    }

    [Fact]
    public void TheDeepestProcessesAreKilledFirstAndTheRootLast()
    {
        var system = FakeSystem.Standard();
        system.Children[Root] = [200, 300];
        system.Children[200] = [210];
        system.Children[210] = [211];

        ProcessTree.KillWithoutStop(Root, () => false, system);

        Assert.Equal([211, 210, 300, 200, Root], system.Killed);
    }

    [Fact]
    public void ARootThatCannotBeSignalledIsReported()
    {
        var system = FakeSystem.Standard();
        system.Errors[Root] = Eperm;

        var error = Assert.Throws<Win32Exception>(() => ProcessTree.KillWithoutStop(Root, () => false, system));

        Assert.Equal(Eperm, error.NativeErrorCode);
    }

    [Fact]
    public void ARootThatIsAlreadyGoneIsNotAnError()
    {
        var system = FakeSystem.Standard();
        system.Errors[Root] = Esrch;

        ProcessTree.KillWithoutStop(Root, () => false, system);

        Assert.Equal([Root], system.Killed);
    }

    [Fact]
    public void ARootThatHasExitedIsNotSignalled()
    {
        var system = FakeSystem.Standard();
        system.Children[Root] = [200];

        ProcessTree.KillWithoutStop(Root, () => true, system);

        Assert.Empty(system.Killed);
    }

    /// <summary>
    /// A process table in memory: this process is 10, its parent 20, grandparent 30, then launchd.
    /// Killing a pid records it and removes it from the table; nothing is ever signalled.
    /// </summary>
    private sealed class FakeSystem : ProcessTree.ISystem
    {
        public Dictionary<int, int> Parents { get; } = [];

        public Dictionary<int, int[]> Children { get; } = [];

        public Dictionary<int, int> Errors { get; } = [];

        public List<int> Killed { get; } = [];

        public List<int> ChildrenRead { get; } = [];

        public int Self => ProcessTreeTests.Self;

        public static FakeSystem Standard()
        {
            var system = new FakeSystem();
            system.Parents[ProcessTreeTests.Self] = Parent;
            system.Parents[Parent] = Grandparent;
            system.Parents[Grandparent] = ProcessTree.Launchd;
            return system;
        }

        public int ParentOf(int pid) => Parents.TryGetValue(pid, out var parent) ? parent : -1;

        public IReadOnlyList<int> ChildrenOf(int pid)
        {
            ChildrenRead.Add(pid);
            return Children.TryGetValue(pid, out var children) ? children : [];
        }

        public int Kill(int pid)
        {
            Killed.Add(pid);
            foreach (var (parent, children) in Children.ToList())
            {
                Children[parent] = [.. children.Where(child => child != pid)];
            }

            return Errors.GetValueOrDefault(pid);
        }
    }
}

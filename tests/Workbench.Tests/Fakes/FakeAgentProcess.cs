using System.Diagnostics;
using System.Globalization;

namespace Workbench.Tests.Fakes;

/// <summary>
/// Runs <c>Workbench.FakeAgent</c> (tests/Workbench.FakeAgent): an agent process that has started
/// one child process. Used by <see cref="FakeRuntimeSession"/> and the process tree tests (WB-013).
/// </summary>
/// <remarks>
/// <para>
/// Test support, not the product's process tree termination: WB-026 owns stopping a session's
/// real process tree, and WB-064 the reaping of orphaned agents. <see cref="KillTreeAsync"/> is the
/// minimum the fake needs, using the .NET API spec 2.12 names
/// (<c>Process.Kill(entireProcessTree: true)</c>).
/// </para>
/// <para>
/// Only processes this class started are signalled: the agent through the <see cref="Process"/>
/// that started it, and its child only through a handle opened while the agent was alive and had
/// just reported that child's id. Nothing is looked up or killed by name. The executable is
/// started from an absolute path, with an argument list and no shell (SEC-04).
/// </para>
/// <para>
/// The child inherits the agent's standard output, so <see cref="BothEnded"/> completes only when
/// both processes have closed it, that is, when both have ended. That is the proof the tests use,
/// beside each process's own exit.
/// </para>
/// </remarks>
internal sealed class FakeAgentProcess : IAsyncDisposable
{
    /// <summary>How long the fake agent and its child live if nothing stops them.</summary>
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(5);

    /// <summary>An upper bound for the processes to start or to end. Not a delay: nothing waits for it to pass.</summary>
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly Process _agent;
    private readonly Process _child;
    private readonly Lock _gate = new();
    private Task? _kill;

    private FakeAgentProcess(Process agent, Process child, Task bothEnded)
    {
        _agent = agent;
        _child = child;
        BothEnded = bothEnded;
        AgentId = agent.Id;
        ChildId = child.Id;
    }

    /// <summary>The absolute path of the fake agent executable, copied next to the test assembly.</summary>
    public static string ExecutablePath =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Workbench.FakeAgent.exe" : "Workbench.FakeAgent");

    public int AgentId { get; }

    public int ChildId { get; }

    /// <summary>The agent's id, then the child's.</summary>
    public IReadOnlyList<int> ProcessIds => [AgentId, ChildId];

    /// <summary>Completes when the agent's standard output reaches end of file: both processes have ended.</summary>
    public Task BothEnded { get; }

    public bool AgentHasExited => _agent.HasExited;

    public bool ChildHasExited => _child.HasExited;

    /// <summary>
    /// Starts the agent and returns once both it and its child have reported their ids. When
    /// <paramref name="ct"/> is cancelled first, ends the tree and throws.
    /// </summary>
    public static async Task<FakeAgentProcess> StartAsync(TimeSpan lifetime, CancellationToken ct)
    {
        var path = ExecutablePath;
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new InvalidOperationException($"The fake agent is missing at {path}: build Workbench.sln first.");
        }

        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("agent");
        start.ArgumentList.Add(((int)Math.Ceiling(lifetime.TotalSeconds)).ToString(CultureInfo.InvariantCulture));

        var agent = Process.Start(start) ?? throw new InvalidOperationException("The fake agent did not start.");
        Process? child = null;
        try
        {
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(ct);
            bounded.CancelAfter(Bound);

            int? reportedChild = null;
            int? childSelf = null;
            while (reportedChild is null || childSelf is null)
            {
                var line = await agent.StandardOutput.ReadLineAsync(bounded.Token)
                    ?? throw new InvalidOperationException("The fake agent ended before it reported its child.");
                var parts = line.Split(' ');
                if (parts is ["agent", var self, var spawned] && Parse(self) == agent.Id)
                {
                    reportedChild = Parse(spawned);
                }
                else if (parts is ["child", var pid])
                {
                    childSelf = Parse(pid);
                }
                else
                {
                    throw new InvalidOperationException($"The fake agent wrote an unexpected line: {line}");
                }
            }

            if (reportedChild != childSelf)
            {
                throw new InvalidOperationException(
                    $"The agent reported child {reportedChild} but the child reported {childSelf}.");
            }

            // Opened while the agent is alive and has just named it, so it is our descendant.
            child = Process.GetProcessById(reportedChild.Value);
            var bothEnded = DrainAsync(agent.StandardOutput);
            return new FakeAgentProcess(agent, child, bothEnded);
        }
        catch
        {
            agent.Kill(entireProcessTree: true);
            await agent.WaitForExitAsync(CancellationToken.None).WaitAsync(Bound, CancellationToken.None);
            agent.Dispose();
            child?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Ends the agent and every process under it with <c>Process.Kill(entireProcessTree: true)</c>,
    /// and returns once both processes have ended and the output pipe is closed. Idempotent.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The child outlived the tree kill. It is then killed through its handle, so nothing is left
    /// running, and the failure still surfaces.
    /// </exception>
    public Task KillTreeAsync()
    {
        lock (_gate)
        {
            return _kill ??= KillTreeCoreAsync();
        }
    }

    /// <summary>
    /// Ends the agent only, not its tree, and waits for it. For the control test that shows a
    /// surviving child is detected. Then call <see cref="KillOrphanedChildAsync"/>.
    /// </summary>
    public async Task KillAgentOnlyAsync()
    {
        _agent.Kill(entireProcessTree: false);
        await _agent.WaitForExitAsync(CancellationToken.None).WaitAsync(Bound, CancellationToken.None);
    }

    /// <summary>Ends the child through the handle opened at start, and waits until both have ended.</summary>
    public async Task KillOrphanedChildAsync()
    {
        if (!_child.HasExited)
        {
            _child.Kill();
        }

        await _child.WaitForExitAsync(CancellationToken.None).WaitAsync(Bound, CancellationToken.None);
        await BothEnded.WaitAsync(Bound, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await KillTreeAsync();
        }
        finally
        {
            _agent.Dispose();
            _child.Dispose();
        }
    }

    private async Task KillTreeCoreAsync()
    {
        if (_agent.HasExited)
        {
            // Nothing left to kill as a tree: the agent ended by itself (its lifetime ran out).
            await KillOrphanedChildAsync();
            return;
        }

        try
        {
            _agent.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException) when (_agent.HasExited)
        {
            // It ended between the check and the kill.
        }

        await _agent.WaitForExitAsync(CancellationToken.None).WaitAsync(Bound, CancellationToken.None);

        try
        {
            await _child.WaitForExitAsync(CancellationToken.None).WaitAsync(Bound, CancellationToken.None);
            await BothEnded.WaitAsync(Bound, CancellationToken.None);
        }
        catch (TimeoutException) when (!_child.HasExited)
        {
            await KillOrphanedChildAsync();
            throw new InvalidOperationException(
                $"Child process {ChildId} outlived the process tree kill of agent {AgentId}.");
        }
    }

    private static async Task DrainAsync(StreamReader output)
    {
        while (await output.ReadLineAsync(CancellationToken.None) is not null)
        {
        }
    }

    private static int Parse(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
}

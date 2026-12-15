using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.App.Services;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-046: Stop and Quit end the real process tree, not a fake of it. Real <c>Workbench.FakeAgent</c>
/// processes (an agent and the child it started), the real session manager, the real stopper and the
/// real process table. Where a test says the runtime is stubborn, the runtime's own stop does
/// nothing, so only the Workbench's own kill can end the processes.
/// </summary>
/// <remarks>
/// WB-042 tested the quit path with fakes (a recording host). These tests run the same
/// <c>ShutdownCoordinator</c> over a real host whose session manager owns live processes.
/// </remarks>
public sealed class RealProcessStopTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private readonly string _data = Path.Combine(Path.GetTempPath(), "wb046-data-" + Guid.NewGuid().ToString("N"));
    private readonly List<FakeRuntimeSession> _started = [];
    private readonly SystemProcessTable _table = new();

    public ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_data);
        return ValueTask.CompletedTask;
    }

    /// <summary>Whatever a failed test left running is ended here, so no test leaks a process.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var session in _started)
        {
            await session.DisposeAsync();
        }

        Directory.Delete(_data, recursive: true);
    }

    [Fact]
    public async Task StopEndsTheAgentAndItsChildEvenWhenTheRuntimeDoesNothing()
    {
        await using var manager = NewManager(stubborn: true);
        var info = await StartAsync(manager);
        var pids = Pids();
        AssertAllRunning(pids);

        await manager.StopAsync(info.Id, Ct).WaitAsync(Bound, Ct);

        AssertNoneRunning(pids);
        var ended = manager.Find(info.Id)!;
        Assert.Equal(SessionStatus.Stopped, ended.Status);
        Assert.Equal(ExitReason.StoppedByUser, ended.ExitReason);
    }

    [Fact]
    public async Task StopAllEndsEverySessionsAgentAndChild()
    {
        await using var manager = NewManager(stubborn: true);
        await StartAsync(manager);
        await StartAsync(manager);
        var pids = Pids();
        Assert.Equal(4, pids.Distinct().Count());
        AssertAllRunning(pids);

        await manager.StopAllAsync(Ct).WaitAsync(Bound, Ct);

        AssertNoneRunning(pids);
        Assert.All(manager.List(), session => Assert.Equal(SessionStatus.Stopped, session.Status));
    }

    /// <summary>Quit: the shutdown request is held back, the host stops and is disposed, the processes end, and only then does the shutdown run.</summary>
    [Fact]
    public async Task QuitThroughTheShutdownCoordinatorEndsTheProcessesBeforeTheShutdownRuns()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton<ISessionManager>(_ => NewManager(stubborn: true));
        using var host = builder.Build();
        await host.StartAsync(Ct);
        var manager = host.Services.GetRequiredService<ISessionManager>();
        await StartAsync(manager);
        await StartAsync(manager);
        var pids = Pids();
        AssertAllRunning(pids);

        var coordinator = new ShutdownCoordinator(host, NullLogger<ShutdownCoordinator>.Instance);
        var alive = new List<bool>();
        var request = new ShutdownRequestedEventArgs();
        coordinator.OnShutdownRequested(request, () => alive.Add(pids.Any(IsRunning)));
        Assert.True(request.Cancel);
        await coordinator.Stopping!.WaitAsync(Bound, Ct);

        // The shutdown ran once, and by then no process was left.
        Assert.Equal([false], alive);
        AssertNoneRunning(pids);
        Assert.True(coordinator.HostStopped);
    }

    /// <summary>The same quit with a runtime that stops its own process tree: nothing is left either way.</summary>
    [Fact]
    public async Task QuitWithACooperatingRuntimeLeavesNothingRunning()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton<ISessionManager>(_ => NewManager(stubborn: false));
        using var host = builder.Build();
        await host.StartAsync(Ct);
        await StartAsync(host.Services.GetRequiredService<ISessionManager>());
        var pids = Pids();
        AssertAllRunning(pids);

        var coordinator = new ShutdownCoordinator(host, NullLogger<ShutdownCoordinator>.Instance);
        coordinator.OnShutdownRequested(new ShutdownRequestedEventArgs(), () => { });
        await coordinator.Stopping!.WaitAsync(Bound, Ct);

        AssertNoneRunning(pids);
    }

    private ISessionManager NewManager(bool stubborn) =>
        SessionManagerFactory.Create(
            new Runtime(new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), new ManualTimeProvider()), _started, stubborn),
            new SessionManagerSettings { DataRoot = _data });

    private static async Task<SessionInfo> StartAsync(ISessionManager manager)
    {
        var info = await manager.StartAsync(new StartSessionRequest { WorkingDirectory = Path.GetTempPath(), Prompt = "go" }, Ct);
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        bound.CancelAfter(Bound);
        while (manager.Find(info.Id)?.Status != SessionStatus.Running)
        {
            await Task.Delay(10, bound.Token);
        }

        return info;
    }

    private List<int> Pids() => [.. _started.SelectMany(session => session.ProcessIds)];

    private bool IsRunning(int pid) => _table.Capture(pid) is not null;

    private void AssertAllRunning(IEnumerable<int> pids) =>
        Assert.All(pids, pid => Assert.True(IsRunning(pid), $"Process {pid} should be running before the stop."));

    private void AssertNoneRunning(IEnumerable<int> pids) =>
        Assert.All(pids, pid => Assert.False(IsRunning(pid), $"Process {pid} outlived the stop."));

    /// <summary>The fake runtime, remembering its sessions, optionally with a stop that ends nothing.</summary>
    private sealed class Runtime(FakeSessionRuntime inner, List<FakeRuntimeSession> started, bool stubborn) : ISessionRuntime
    {
        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
        {
            var session = await inner.StartAsync(request, ct);
            lock (started)
            {
                started.Add(session);
            }

            return stubborn ? new StubbornSession(session) : session;
        }
    }

    private sealed class StubbornSession(IRuntimeSession inner) : IRuntimeSession
    {
        public string SessionId => inner.SessionId;

        public IAsyncEnumerable<RuntimeEvent> Events => inner.Events;

        public IReadOnlyCollection<int> ProcessIds => inner.ProcessIds;

        public AgentResolution Agent => inner.Agent;

        public Task SendAsync(string input, CancellationToken ct) => inner.SendAsync(input, ct);

        // The runtime does not end its own processes: the Workbench has to.
        public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

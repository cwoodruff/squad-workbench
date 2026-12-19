using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.Processes;

namespace Workbench.Tests.Processes;

/// <summary>
/// <see cref="SquadCliRunner"/> (WB-049): the only process surface WB-050 consumes. Nothing starts
/// unless the locator found <c>squad</c>, and every run gets Squad's bounds.
/// </summary>
public sealed class SquadCliRunnerTests : IDisposable
{
    private readonly ProcessTestTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public async Task AFoundSquadRunsWithTenSecondsAndOneMebibyte()
    {
        var runner = new RecordingRunner();
        var located = new SquadCliLocation(SquadCliStatus.Found, ProcessTestTree.FakeSquadPath, ExecutableKind.Native, null);

        await new SquadCliRunner(new FixedLocator(located), runner).RunAsync(["health", "--json"], _tree.Root, Ct);

        var request = Assert.Single(runner.Requests);
        Assert.Equal(ProcessTestTree.FakeSquadPath, request.ExecutablePath);
        Assert.Equal(["health", "--json"], request.Arguments);
        Assert.Equal(_tree.Root, request.WorkingDirectory);
        Assert.Equal(TimeSpan.FromSeconds(10), request.Timeout);
        Assert.Equal(1024 * 1024, request.MaxOutputBytes);
    }

    [Fact]
    public async Task NotFoundStartsNothing()
    {
        var runner = new RecordingRunner();

        var result = await new SquadCliRunner(new FixedLocator(SquadCliLocation.NotFound), runner).RunAsync(["health"], _tree.Root, Ct);

        Assert.Equal(ProcessOutcome.NotFound, result.Outcome);
        Assert.Equal(SquadCliLocation.NotFound.Reason, result.Reason);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    [Trait("Security", "SEC-05")]
    public async Task UnavailableStartsNothingAndKeepsTheReason()
    {
        var runner = new RecordingRunner();
        var location = new SquadCliLocation(SquadCliStatus.Unavailable, null, ExecutableKind.WindowsShim, "Only squad.cmd was found (SEC-05).");

        var result = await new SquadCliRunner(new FixedLocator(location), runner).RunAsync(["health"], _tree.Root, Ct);

        Assert.Equal(ProcessOutcome.Unavailable, result.Outcome);
        Assert.Equal(location.Reason, result.Reason);
        Assert.Empty(runner.Requests);
    }

    [Fact]
    public async Task EndToEndTheFakeSquadOnPathRuns()
    {
        var directory = Path.GetDirectoryName(ProcessTestTree.FakeSquadPath)!;
        var locator = new SquadCliLocator(() => directory, OperatingSystem.IsWindows(), () => ".EXE;.CMD");

        var result = await new SquadCliRunner(locator, new BoundedProcessRunner()).RunAsync(["print-args", "health", "--json"], _tree.Root, Ct);

        Assert.Equal(ProcessOutcome.Exited, result.Outcome);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["health", "--json"], JsonSerializer.Deserialize<string[]>(result.StdOut)!);
    }

    [Fact]
    public void AddWorkbenchCoreRegistersTheSquadCliRunner()
    {
        var services = new ServiceCollection().AddWorkbenchCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<SquadCliRunner>(provider.GetRequiredService<ISquadCliRunner>());
        Assert.IsType<SquadCliLocator>(provider.GetRequiredService<ISquadCliLocator>());
        Assert.IsType<BoundedProcessRunner>(provider.GetRequiredService<IBoundedProcessRunner>());
    }

    private sealed class FixedLocator(SquadCliLocation location) : ISquadCliLocator
    {
        public SquadCliLocation Locate() => location;
    }

    private sealed class RecordingRunner : IBoundedProcessRunner
    {
        public List<ProcessRunRequest> Requests { get; } = [];

        public Task<ProcessRunResult> RunAsync(ProcessRunRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new ProcessRunResult(ProcessOutcome.Exited, 0, [], string.Empty, null));
        }
    }
}

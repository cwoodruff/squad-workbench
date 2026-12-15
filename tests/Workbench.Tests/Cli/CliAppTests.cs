using Workbench.Cli;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Cli;

/// <summary>WB-028: the harness runs a whole fake-runtime session, reports how it ended, and Ctrl+C leaves no process behind.</summary>
public sealed class CliAppTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("wb-cli-").FullName;

    private readonly ManualTimeProvider _time = new();

    private readonly CancellationTokenSource _clock = new();

    private readonly StringWriter _out = new();

    private readonly StringWriter _err = new();

    public void Dispose()
    {
        _clock.Cancel();
        _clock.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    [Fact]
    public async Task AFullSessionPrintsItsTranscriptAndTheAgentAndExitsZero()
    {
        PlayThrough();

        var code = await RunAsync(["run", Path.GetTempPath(), "go", "--agent", "kane"], "plain-completion", CancellationToken.None);

        Assert.Equal(CliApp.Completed, code);
        var text = _out.ToString();
        Assert.Contains("agent:", text, StringComparison.Ordinal);
        Assert.Contains("[User] go", text, StringComparison.Ordinal);
        Assert.Contains("Looking at the repository.", text, StringComparison.Ordinal);
        Assert.Contains("Done.", text, StringComparison.Ordinal);
        Assert.Contains("session Completed", text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, _err.ToString());
    }

    [Fact]
    public async Task AFailedSessionExitsNonZero()
    {
        PlayThrough();

        var code = await RunAsync(["run", Path.GetTempPath(), "go"], "failure", CancellationToken.None);

        Assert.Equal(CliApp.Failed, code);
        Assert.Contains("session Failed", _out.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CtrlCStopsTheSessionEndsTheWholeTreeAndExitsWithTheStoppedCode()
    {
        using var ctrlC = new CancellationTokenSource();
        var capture = new CapturingRuntime(new FakeSessionRuntime(ScenarioCatalog.Load("agent-process"), _time));
        var running = CliApp.RunAsync(
            ["run", Path.GetTempPath(), "go"],
            () => capture,
            new SessionManagerSettings { DataRoot = _data },
            _out,
            _err,
            ctrlC.Token);

        await capture.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var pids = capture.ProcessIds;
        Assert.True(pids.Count >= 2);
        var table = new SystemProcessTable();
        Assert.All(pids, pid => Assert.NotNull(table.Capture(pid)));

        await ctrlC.CancelAsync();
        var code = await running.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Stopped, code);
        Assert.All(pids, pid => Assert.Null(table.Capture(pid)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("run")]
    [InlineData("run x")]
    [InlineData("run x y --agent")]
    [InlineData("frob x y")]
    public async Task WrongArgumentsPrintUsageAndExitWithTheUsageCode(string line)
    {
        var args = line.Length == 0 ? [] : line.Split(' ');

        var code = await RunAsync(args, "plain-completion", CancellationToken.None);

        Assert.Equal(CliApp.Usage, code);
        Assert.Contains("usage:", _err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFolderIsReportedAndNothingStarts()
    {
        var code = await RunAsync(["run", Path.Combine(_data, "nope"), "go"], "plain-completion", CancellationToken.None);

        Assert.Equal(CliApp.Usage, code);
        Assert.Contains("does not exist", _err.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AFallbackIsSaidPlainly()
    {
        Assert.Contains("fell back", CliApp.Describe(AgentResolution.From("kane", "coordinator")), StringComparison.Ordinal);
        Assert.DoesNotContain("fell back", CliApp.Describe(AgentResolution.From("kane", "kane")), StringComparison.Ordinal);
    }

    private Task<int> RunAsync(string[] args, string scenario, CancellationToken stop) =>
        CliApp.RunAsync(
            args,
            () => new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time),
            new SessionManagerSettings { DataRoot = _data },
            _out,
            _err,
            stop);

    private void PlayThrough() =>
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_clock.IsCancellationRequested)
                {
                    await _time.AdvanceToNextTimerAsync(_clock.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // The test ended.
            }
        });

    /// <summary>Hands the test the process ids of the session the harness started.</summary>
    private sealed class CapturingRuntime(ISessionRuntime inner) : ISessionRuntime
    {
        private IRuntimeSession? _session;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyCollection<int> ProcessIds => _session?.ProcessIds ?? [];

        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
        {
            _session = await inner.StartAsync(request, ct);
            Started.TrySetResult();
            return _session;
        }
    }
}

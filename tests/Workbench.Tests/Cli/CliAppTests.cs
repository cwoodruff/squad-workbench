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

    /// <summary>
    /// #184: the session's pump prints entries on its own thread while the harness writes the
    /// agent line. Holding that line back until a streamed entry is half printed used to land it
    /// inside the entry ("[Assistant] Lookingagent: kane"). The writer below forces that order.
    /// </summary>
    [Fact]
    public async Task TheAgentLineComesFirstAndNeverSplitsAStreamedEntry()
    {
        PlayThrough();
        var runtime = new PartialSignallingRuntime(new FakeSessionRuntime(ScenarioCatalog.Load("plain-completion"), _time));
        using var output = new HeaderAfterPartialWriter(runtime.PartialApplied.Task);

        var code = await CliApp.RunAsync(
            ["run", Path.GetTempPath(), "go", "--agent", "kane"],
            () => runtime,
            new SessionManagerSettings { DataRoot = _data },
            output,
            _err,
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(CliApp.Completed, code);
        Assert.True(output.WaitedForThePartial);
        var lines = output.ToString().Split(Environment.NewLine);
        Assert.StartsWith("agent: ", lines[0], StringComparison.Ordinal);
        Assert.Equal(1, lines.Count(line => line.Contains("agent:", StringComparison.Ordinal)));
        Assert.Contains("[Assistant] Looking at the repository.", lines);
        Assert.Contains("[User] go", lines);
        Assert.Contains("session Completed", lines);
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

    /// <summary>Signals once the session has taken a partial assistant text and asked for the next event.</summary>
    private sealed class PartialSignallingRuntime(ISessionRuntime inner) : ISessionRuntime
    {
        public TaskCompletionSource PartialApplied { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public RuntimeCapabilities Capabilities => inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct) =>
            new Session(await inner.StartAsync(request, ct), PartialApplied);

        private sealed class Session(IRuntimeSession inner, TaskCompletionSource partialApplied) : IRuntimeSession
        {
            public string SessionId => inner.SessionId;

            public IAsyncEnumerable<RuntimeEvent> Events => Signal(inner.Events);

            public IReadOnlyCollection<int> ProcessIds => inner.ProcessIds;

            public AgentResolution Agent => inner.Agent;

            public Task SendAsync(string input, CancellationToken ct) => inner.SendAsync(input, ct);

            public Task StopAsync(CancellationToken ct) => inner.StopAsync(ct);

            public ValueTask DisposeAsync() => inner.DisposeAsync();

            private async IAsyncEnumerable<RuntimeEvent> Signal(IAsyncEnumerable<RuntimeEvent> events)
            {
                await foreach (var runtimeEvent in events.ConfigureAwait(false))
                {
                    yield return runtimeEvent;

                    // The consumer is back for the next event: it has recorded (and printed) this one.
                    if (runtimeEvent is AssistantText { IsFinal: false })
                    {
                        partialApplied.TrySetResult();
                    }
                }
            }
        }
    }

    /// <summary>Holds the agent line back until the session has recorded a partial text, the order that broke #184.</summary>
    private sealed class HeaderAfterPartialWriter(Task partialApplied) : StringWriter
    {
        public bool WaitedForThePartial { get; private set; }

        public override void WriteLine(string? value)
        {
            if (value is not null && value.StartsWith("agent:", StringComparison.Ordinal))
            {
                WaitedForThePartial = partialApplied.Wait(TimeSpan.FromSeconds(10));
            }

            base.WriteLine(value);
        }
    }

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

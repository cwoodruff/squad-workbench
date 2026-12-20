using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core.Health;
using Workbench.Core.Processes;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;
using Workbench.Tests.Processes;

namespace Workbench.Tests.Health;

/// <summary>
/// <see cref="SquadHealthRunner"/> (WB-050) over the real <see cref="SquadCliRunner"/>, locator and
/// bounded runner, with the shared fake <c>squad</c> (tests/Workbench.FakeSquad) found on a
/// <c>PATH</c> that holds only its folder. The fake answers <c>squad --version</c> and
/// <c>squad health --json</c> from a scenario file in each test's project folder.
/// </summary>
public sealed class SquadHealthEndToEndTests : IDisposable
{
    private readonly ProcessTestTree _tree = new();
    private readonly List<IDisposable> _disposables = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        _tree.Dispose();
    }

    /// <summary>
    /// AC 1 end to end: each WB-014 fixture, emitted by the fake with the exit code it was captured
    /// with (fixtures.json; 1 for every failing report), gives the same result as parsing the file.
    /// </summary>
    [Theory]
    [MemberData(nameof(HealthReportParserTests.Fixtures), MemberType = typeof(HealthReportParserTests))]
    public async Task EveryFixtureThroughTheFakeSquadGivesTheParsedResult(string fixture, bool? overall, string statuses, string backend, string teamRoot)
    {
        var exitCode = CapturedExitCode(fixture);
        var project = Project(new()
        {
            // Not the fixtures' cliVersion (2.0.0), so a lost --version cannot pass on the fallback.
            ["--version"] = ["print", "2.0.1\n"],
            ["health --json"] = ["emit-file", HealthReportParserTests.FixturePath(fixture), exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)],
        });

        var result = await HealthRunner().RunAsync(project, Ct);

        Assert.True(result.Available, result.UnavailableReason);
        Assert.Equal("2.0.1", result.SquadVersion);
        Assert.Equal(overall, result.OverallPass);
        Assert.Equal(statuses, string.Join(' ', result.Checks.Select(check => check.Status)));
        Assert.Equal(new HealthMetadata(backend, teamRoot, teamRoot + "/.squad"), result.Metadata);
        Assert.Equal(overall == false ? 1 : 0, exitCode);

        var parsed = HealthReportParser.Parse(File.ReadAllBytes(HealthReportParserTests.FixturePath(fixture)), out _)!;
        Assert.Equal(Describe(parsed.Checks), Describe(result.Checks));
        Assert.Equal(["--version", "health --json"], Calls(project));
    }

    [Fact]
    public async Task AMissingSquadIsAResultAndStartsNothing()
    {
        var empty = _tree.Dir("empty-bin");
        var cli = new SquadCliRunner(new SquadCliLocator(() => empty, OperatingSystem.IsWindows(), () => ".EXE;.CMD"), new BoundedProcessRunner());
        var runner = Track(new SquadHealthRunner(cli, NullLogger<SquadHealthRunner>.Instance, TimeProvider.System));

        var result = await runner.RunAsync(_tree.Dir("project"), Ct);

        Assert.False(result.Available);
        Assert.False(string.IsNullOrEmpty(result.UnavailableReason));
    }

    [Fact]
    public async Task ACrashingSquadIsUnavailable()
    {
        var project = Project(new() { ["--version"] = ["crash"], ["health --json"] = ["crash"] });

        var result = await HealthRunner().RunAsync(project, Ct);

        Assert.False(result.Available);
        Assert.Equal("squad health ended abnormally.", result.UnavailableReason);
    }

    [Fact]
    public async Task AFloodingSquadIsStoppedAtTheCap()
    {
        var project = Project(new() { ["--version"] = ["print", "2.0.0"], ["health --json"] = ["flood", "stdout"] });

        var result = await HealthRunner().RunAsync(project, Ct);

        Assert.False(result.Available);
        Assert.Equal("squad health wrote more than 1 MiB of output and was stopped.", result.UnavailableReason);
    }

    /// <summary>
    /// AC 3: session start time is unaffected when <c>squad</c> hangs. Both <c>squad</c> commands
    /// hang (each with a child holding the pipe). While the health run is still in flight, a session
    /// starts as quickly as one with no health run at all; the health run is then ended by disposing
    /// the runner, and no fake process is left.
    /// </summary>
    [Fact]
    public async Task SessionStartTimeIsUnaffectedWhenSquadHangs()
    {
        var healthPids = Path.Combine(_tree.Root, "health-pids.txt");
        var versionPids = Path.Combine(_tree.Root, "version-pids.txt");
        var project = Project(new()
        {
            ["--version"] = ["hang-with-grandchild", "300", versionPids],
            ["health --json"] = ["hang-with-grandchild", "300", healthPids],
        });

        await using var sessions = new SessionHarness();
        var baseline = await sessions.TimeStartAsync(project);

        var runner = HealthRunner();
        var health = runner.RunAsync(project, Ct);
        var healthLine = await WaitForLineAsync(healthPids);
        var versionLine = await WaitForLineAsync(versionPids);
        var pids = ProcessTestTree.ParsePids(Encoding.UTF8.GetBytes(healthLine + versionLine));

        try
        {
            var withHang = await sessions.TimeStartAsync(project);

            Assert.False(health.IsCompleted, "The health run ended before the session started, so the test proves nothing.");
            Assert.True(
                withHang < baseline + TimeSpan.FromSeconds(2) && withHang < TimeSpan.FromSeconds(5),
                $"Session start took {withHang} with squad hanging, against {baseline} without.");

            runner.Dispose();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => health.WaitAsync(ProcessTestTree.Bound, Ct));
            Assert.Equal(4, pids.Count);
            foreach (var pid in pids)
            {
                Assert.False(await ProcessTestTree.StillRunningAfterBoundAsync(pid), $"Fake squad {pid} is still running after the runner was disposed.");
            }
        }
        finally
        {
            foreach (var pid in pids)
            {
                ProcessTestTree.KillIfFakeSquad(pid);
            }
        }
    }

    [Fact]
    public async Task ASecondCallWithinTheCacheLifetimeStartsNoProcess()
    {
        var project = Project(new()
        {
            ["--version"] = ["print", "2.0.1\n"],
            ["health --json"] = ["emit-file", HealthReportParserTests.FixturePath("health/pass.json")],
        });
        var runner = HealthRunner();

        var first = await runner.RunAsync(project, Ct);
        var second = await runner.RunAsync(project, Ct);

        Assert.Same(first, second);
        Assert.Equal("2.0.1", first.SquadVersion);
        Assert.Equal(["--version", "health --json"], Calls(project));
    }

    private static int CapturedExitCode(string fixture)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(HealthReportParserTests.FixturePath("fixtures.json")));
        return manifest.RootElement.GetProperty("fixtures").EnumerateArray()
            .Single(entry => entry.GetProperty("path").GetString() == fixture)
            .GetProperty("exitCode").GetInt32();
    }

    private static List<string> Describe(IReadOnlyList<HealthCheck> checks) =>
        [.. checks.Select(check => $"{check.Id}|{check.Status}|{check.Message}|{string.Join("¦", check.Diagnostics)}")];

    private static List<string> Calls(string project) =>
        [.. File.ReadAllLines(Path.Combine(project, ".fake-squad-calls.txt")).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Waits, bounded, until the fake has written a whole line to <paramref name="path"/>, and returns
    /// the text. The fake writes it with File.WriteAllText, which holds the file open for writing with
    /// FileShare.Read until it is done. File.ReadAllText asks for FileShare.Read only, which does not
    /// allow that open write handle, so on Windows a read that lands in that window throws a sharing
    /// violation (#237). Reading with FileShare.ReadWrite allows it; a read inside the window can see
    /// a partial line, and the loop waits for the newline.
    /// </summary>
    private static async Task<string> WaitForLineAsync(string path)
    {
        var deadline = DateTime.UtcNow + ProcessTestTree.Bound;
        var text = string.Empty;
        while (!text.EndsWith('\n') && DateTime.UtcNow < deadline)
        {
            if (File.Exists(path))
            {
                text = ReadSharedText(path);
            }

            if (!text.EndsWith('\n'))
            {
                await Task.Delay(50, Ct);
            }
        }

        Assert.True(text.EndsWith('\n'), $"{path} did not hold a whole line within {ProcessTestTree.Bound}.");
        return text;
    }

    /// <summary>Reads the file while another process may still hold it open for writing.</summary>
    private static string ReadSharedText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private string Project(Dictionary<string, string[]> scenario)
    {
        var project = _tree.Dir("project");
        File.WriteAllText(Path.Combine(project, ".fake-squad.json"), JsonSerializer.Serialize(scenario));
        return project;
    }

    private SquadHealthRunner HealthRunner()
    {
        var directory = Path.GetDirectoryName(ProcessTestTree.FakeSquadPath)!;
        var cli = new SquadCliRunner(new SquadCliLocator(() => directory, OperatingSystem.IsWindows(), () => ".EXE;.CMD"), new BoundedProcessRunner());
        return Track(new SquadHealthRunner(cli, NullLogger<SquadHealthRunner>.Instance, TimeProvider.System));
    }

    private T Track<T>(T disposable)
        where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    /// <summary>A real session manager over the fake runtime, as in SessionManagerTests.</summary>
    private sealed class SessionHarness : IAsyncDisposable
    {
        private readonly JournalTestRoot _root = new();
        private readonly ManualTimeProvider _time = new();
        private readonly CancellationTokenSource _clock = new();
        private readonly SessionManager _manager;

        public SessionHarness()
        {
            _manager = new SessionManager(
                new FakeSessionRuntime(ScenarioCatalog.Load("plain-completion"), _time),
                _root.Journal,
                _root.Processes,
                new SessionStopper(new SystemProcessTable(), new SessionStopperOptions { Grace = TimeSpan.FromMilliseconds(300), ConfirmTimeout = TimeSpan.FromSeconds(3), PollInterval = TimeSpan.FromMilliseconds(10) }),
                new SystemProcessTable(),
                new FakeApprovalBroker(),
                4,
                _time);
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
        }

        public async Task<TimeSpan> TimeStartAsync(string project)
        {
            var clock = Stopwatch.StartNew();
            var info = await _manager.StartAsync(new StartSessionRequest { WorkingDirectory = project, Prompt = "do it" }, Ct);
            clock.Stop();
            await _manager.WaitForEndAsync(info.Id, Ct);
            return clock.Elapsed;
        }

        public async ValueTask DisposeAsync()
        {
            await _clock.CancelAsync();
            await _manager.DisposeAsync();
            _clock.Dispose();
            _root.Dispose();
        }
    }
}

using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core;
using Workbench.Core.Health;
using Workbench.Core.Processes;
using Workbench.Tests.App;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Health;

/// <summary>
/// <see cref="SquadHealthRunner"/> (WB-050) over a scripted <see cref="ISquadCliRunner"/>: the
/// commands it runs, exit codes, the outcome-to-reason mapping, caching and cancellation.
/// </summary>
public sealed class SquadHealthRunnerTests : IDisposable
{
    private static readonly string Project = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wb050-project"));

    private readonly ManualTimeProvider _time = new();
    private readonly List<SquadHealthRunner> _runners = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static byte[] PassReport => File.ReadAllBytes(HealthReportParserTests.FixturePath("health/pass.json"));

    public void Dispose()
    {
        foreach (var runner in _runners)
        {
            runner.Dispose();
        }
    }

    [Fact]
    public async Task ItRunsVersionAndHealthJsonInTheProjectDirectoryThroughTheSquadRunner()
    {
        var cli = new ScriptedCli(Exited(0, PassReport));

        var result = await Create(cli).RunAsync(Project, Ct);

        Assert.True(result.Available);
        Assert.Equal(
            ["--version", "health --json"],
            cli.Calls.Select(call => string.Join(' ', call.Arguments)).Order(StringComparer.Ordinal));
        Assert.All(cli.Calls, call => Assert.Equal(Project, call.WorkingDirectory));
        Assert.Equal("2.0.0", result.SquadVersion);
        Assert.Equal(true, result.OverallPass);
        Assert.Equal(5, result.Checks.Count);
        Assert.Equal("local", result.Metadata!.StateBackend);
    }

    /// <summary>Task 3: exit code 1 with a valid report is a result, not an outage.</summary>
    [Fact]
    public async Task ExitCodeOneWithAValidReportIsAResult()
    {
        var report = File.ReadAllBytes(HealthReportParserTests.FixturePath("health/fail.json"));

        var result = await Create(new ScriptedCli(Exited(1, report))).RunAsync(Project, Ct);

        Assert.True(result.Available);
        Assert.Null(result.UnavailableReason);
        Assert.Equal(false, result.OverallPass);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    [InlineData(127)]
    public async Task AnyOtherExitCodeIsNotAResultEvenWithAReport(int code)
    {
        var result = await Create(new ScriptedCli(Exited(code, PassReport))).RunAsync(Project, Ct);

        Assert.False(result.Available);
        Assert.Contains($"exited with code {code}", result.UnavailableReason, StringComparison.Ordinal);
        Assert.Empty(result.Checks);
        Assert.Null(result.Metadata);
    }

    [Fact]
    public async Task AnUnreadableReportIsUnavailableWithTheParsersReason()
    {
        var result = await Create(new ScriptedCli(Exited(0, Encoding.UTF8.GetBytes("Error: /home/me/secret broke")))).RunAsync(Project, Ct);

        Assert.False(result.Available);
        Assert.Equal("squad health returned a report that could not be read. The health report is not valid JSON.", result.UnavailableReason);
        Assert.Equal("2.0.0", result.SquadVersion);
    }

    /// <summary>Each runner outcome maps to its own reason (design review 1e).</summary>
    [Theory]
    [InlineData(nameof(ProcessOutcome.NotFound), "squad was not found on PATH (test).")]
    [InlineData(nameof(ProcessOutcome.Unavailable), "Only squad.cmd was found (SEC-05, test).")]
    [InlineData(nameof(ProcessOutcome.TimedOut), "squad health did not finish within 10 seconds and was stopped.")]
    [InlineData(nameof(ProcessOutcome.OutputTooLarge), "squad health wrote more than 1 MiB of output and was stopped.")]
    [InlineData(nameof(ProcessOutcome.Crashed), "squad health ended abnormally.")]
    [InlineData(nameof(ProcessOutcome.StartFailed), "The squad command could not be started.")]
    public async Task EachOutcomeHasItsOwnReason(string outcomeName, string expected)
    {
        var outcome = Enum.Parse<ProcessOutcome>(outcomeName);
        var reason = outcome is ProcessOutcome.NotFound or ProcessOutcome.Unavailable ? expected : "/private/path runner text";
        var cli = new ScriptedCli(new ProcessRunResult(outcome, null, PassReport, string.Empty, reason));

        var result = await Create(cli).RunAsync(Project, Ct);

        Assert.False(result.Available);
        Assert.Equal(expected, result.UnavailableReason);
        Assert.Equal("2.0.0", result.SquadVersion); // --version still answered
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public async Task ARunnerReasonIsShownInDisplayForm()
    {
        var cli = new ScriptedCli(new ProcessRunResult(ProcessOutcome.Unavailable, null, [], string.Empty, "shim\u202Efound\n"));

        var result = await Create(cli).RunAsync(Project, Ct);

        Assert.Equal("shim\\u{202E}found\\n", result.UnavailableReason);
    }

    [Fact]
    public async Task AFailedVersionDoesNotHideAGoodReport()
    {
        var cli = new ScriptedCli(Exited(0, PassReport), version: new ProcessRunResult(ProcessOutcome.TimedOut, null, [], string.Empty, "slow"));

        var result = await Create(cli).RunAsync(Project, Ct);

        Assert.True(result.Available);
        Assert.Equal("2.0.0", result.SquadVersion); // from the report's cliVersion
    }

    [Fact]
    public async Task AResultIsCachedPerProjectForThirtySeconds()
    {
        var cli = new ScriptedCli(Exited(0, PassReport));
        var runner = Create(cli);

        var first = await runner.RunAsync(Project, Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        var second = await runner.RunAsync(Project + Path.DirectorySeparatorChar, Ct);

        Assert.Same(first, second);
        Assert.Equal(2, cli.Calls.Count);

        _time.Advance(TimeSpan.FromSeconds(1));
        var third = await runner.RunAsync(Project, Ct);

        Assert.NotSame(first, third);
        Assert.Equal(4, cli.Calls.Count);

        var other = Path.Combine(Project, "other");
        await runner.RunAsync(other, Ct);
        Assert.Equal(6, cli.Calls.Count);
    }

    [Fact]
    public async Task CallsWhileARunIsInFlightShareIt()
    {
        var cli = new ScriptedCli(Exited(0, PassReport)) { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runner = Create(cli);

        var first = runner.RunAsync(Project, Ct);
        var second = runner.RunAsync(Project, Ct);
        cli.Gate.SetResult();

        Assert.Same(await first, await second);
        Assert.Equal(2, cli.Calls.Count);
    }

    [Fact]
    public async Task ACallersCancellationEndsOnlyItsWait()
    {
        var cli = new ScriptedCli(Exited(0, PassReport)) { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var runner = Create(cli);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var cancelled = runner.RunAsync(Project, cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        Assert.All(cli.Tokens, token => Assert.False(token.IsCancellationRequested));
        var shared = runner.RunAsync(Project, Ct);
        cli.Gate.SetResult();
        Assert.True((await shared).Available);
        Assert.Equal(2, cli.Calls.Count);
    }

    /// <summary>
    /// The Squad runner reports cancellation by killing the tree and throwing (no Cancelled outcome).
    /// Disposing the health runner cancels its runs; the exception reaches waiters and nothing is cached.
    /// </summary>
    [Fact]
    public async Task DisposeCancelsTheRunInFlight()
    {
        var cli = new ScriptedCli(Exited(0, PassReport)) { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), HonourCancellation = true };
        var runner = Create(cli);

        var run = runner.RunAsync(Project, Ct);
        await cli.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        runner.Dispose();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        Assert.All(cli.Tokens, token => Assert.True(token.IsCancellationRequested));
        Assert.Throws<ObjectDisposedException>(() => { _ = runner.RunAsync(Project, Ct); });
    }

    [Fact]
    public async Task AFailedRunIsNotCached()
    {
        var cli = new ScriptedCli(Exited(0, PassReport)) { ThrowOnce = new InvalidOperationException("boom") };
        var runner = Create(cli);

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(Project, Ct));
        var result = await runner.RunAsync(Project, Ct);

        Assert.True(result.Available);
    }

    [Theory]
    [InlineData("")]
    [InlineData("relative/project")]
    [InlineData("./project")]
    public async Task ARelativeProjectDirectoryIsRefusedBeforeAnythingRuns(string directory)
    {
        var cli = new ScriptedCli(Exited(0, PassReport));

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Create(cli).RunAsync(directory, Ct));
        Assert.Empty(cli.Calls);
    }

    /// <summary>
    /// SEC-13 (behaviour half of AC 4): the health runner's only outputs are the result it returns and
    /// its log. Messages reach the log only at Debug, the summary and the unavailable reason at
    /// Information and Warning; the product's only log sink is the redacting local file log.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-13")]
    public async Task MessagesGoOnlyToTheReturnedResultAndTheLog()
    {
        var logger = new CapturingLogger();
        var runner = new SquadHealthRunner(new ScriptedCli(Exited(0, PassReport)), logger, _time);
        _runners.Add(runner);

        var result = await runner.RunAsync(Project, Ct);

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains(Project, StringComparison.Ordinal));
        foreach (var check in result.Checks)
        {
            Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message.Contains(check.Message!, StringComparison.Ordinal));
        }

        var unavailable = new CapturingLogger();
        using var failing = new SquadHealthRunner(new ScriptedCli(new ProcessRunResult(ProcessOutcome.Crashed, null, [], string.Empty, null)), unavailable, _time);
        await failing.RunAsync(Project, Ct);
        Assert.Contains(unavailable.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("ended abnormally", StringComparison.Ordinal));
    }

    [Fact]
    public void AddWorkbenchCoreRegistersTheHealthRunnerOverTheSquadRunner()
    {
        var services = new ServiceCollection().AddWorkbenchCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<SquadHealthRunner>(provider.GetRequiredService<ISquadHealthRunner>());
        Assert.Same(provider.GetRequiredService<ISquadHealthRunner>(), provider.GetRequiredService<ISquadHealthRunner>());
    }

    private static ProcessRunResult Exited(int code, byte[] stdout) => new(ProcessOutcome.Exited, code, stdout, string.Empty, null);

    private SquadHealthRunner Create(ISquadCliRunner cli)
    {
        var runner = new SquadHealthRunner(cli, NullLogger<SquadHealthRunner>.Instance, _time);
        _runners.Add(runner);
        return runner;
    }

    /// <summary>Answers <c>--version</c> with "2.0.0" (or <c>version</c>) and anything else with the health result.</summary>
    private sealed class ScriptedCli(ProcessRunResult health, ProcessRunResult? version = null) : ISquadCliRunner
    {
        private readonly ConcurrentQueue<(IReadOnlyList<string> Arguments, string WorkingDirectory)> _calls = new();
        private readonly ConcurrentQueue<CancellationToken> _tokens = new();
        private int _throwTaken;

        public TaskCompletionSource? Gate { get; init; }

        public bool HonourCancellation { get; init; }

        public Exception? ThrowOnce { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IReadOnlyList<(IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls => [.. _calls];

        public IReadOnlyList<CancellationToken> Tokens => [.. _tokens];

        public async Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
        {
            _calls.Enqueue((arguments, workingDirectory));
            _tokens.Enqueue(cancellationToken);
            Started.TrySetResult();
            if (Gate is not null)
            {
                await (HonourCancellation ? Gate.Task.WaitAsync(cancellationToken) : Gate.Task);
            }

            var isVersion = arguments is ["--version"];
            if (!isVersion && Interlocked.Exchange(ref _throwTaken, 1) == 0 && ThrowOnce is { } exception)
            {
                throw exception;
            }

            return isVersion
                ? version ?? new ProcessRunResult(ProcessOutcome.Exited, 0, Encoding.UTF8.GetBytes("2.0.0\n"), string.Empty, null)
                : health;
        }
    }

    private sealed class CapturingLogger : ILogger<SquadHealthRunner>
    {
        private readonly ConcurrentQueue<LogEntry> _entries = new();

        public IReadOnlyList<LogEntry> Entries => [.. _entries];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _entries.Enqueue(new LogEntry(nameof(SquadHealthRunner), logLevel, eventId, formatter(state, exception), exception));
    }
}

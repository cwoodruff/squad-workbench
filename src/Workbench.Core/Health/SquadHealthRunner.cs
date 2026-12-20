using System.Globalization;
using Microsoft.Extensions.Logging;
using Workbench.Core.Processes;
using Workbench.Core.SquadContext;

namespace Workbench.Core.Health;

/// <summary>
/// Runs Squad health through <see cref="ISquadCliRunner"/> only (WB-050): <c>squad --version</c>
/// and <c>squad health --json</c>, concurrently, in the project directory, each bounded at 10 s
/// and 1 MiB by the runner. Exit code 0 or 1 with a readable report is a result. Results are cached
/// per project for <see cref="CacheLifetime"/>, and calls for a project share a run in flight.
/// </summary>
/// <remarks>
/// Results and messages go only to the caller (the Squad tab) and to the local log through
/// <see cref="ILogger"/>, whose only sink in the product is the redacting file log (SEC-13). Nothing
/// on the session start path references this type. Disposing ends any run in flight, which kills
/// the child's process tree.
/// </remarks>
internal sealed class SquadHealthRunner : ISquadHealthRunner, IDisposable
{
    /// <summary>How long a result is reused for the same project.</summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(30);

    private static readonly string[] VersionArguments = ["--version"];
    private static readonly string[] HealthArguments = ["health", "--json"];

    // LoggerMessage.Define rather than the [LoggerMessage] generator: Core's compile-set guard.
    private static readonly Action<ILogger, string, bool?, int, Exception?> LogResult =
        LoggerMessage.Define<string, bool?, int>(
            LogLevel.Information,
            new EventId(1, nameof(LogResult)),
            "Squad health for {Project}: overall pass {OverallPass}, {CheckCount} checks");

    private static readonly Action<ILogger, string, HealthStatus, string?, Exception?> LogCheck =
        LoggerMessage.Define<string, HealthStatus, string?>(
            LogLevel.Debug,
            new EventId(2, nameof(LogCheck)),
            "Squad health check {CheckId}: {Status}. {Message}");

    private static readonly Action<ILogger, string, string, Exception?> LogUnavailable =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(3, nameof(LogUnavailable)),
            "Squad health for {Project} is unavailable: {Reason}");

    private readonly ISquadCliRunner _cli;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.FromComparison(RealPath.Comparison));
    private readonly CancellationTokenSource _disposed = new();

    public SquadHealthRunner(ISquadCliRunner cli, ILogger<SquadHealthRunner> logger, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(cli);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);
        _cli = cli;
        _logger = logger;
        _time = time;
    }

    public Task<HealthResult> RunAsync(string projectDir, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectDir);
        if (!Path.IsPathFullyQualified(projectDir))
        {
            throw new ArgumentException("The project directory must be an absolute path.", nameof(projectDir));
        }

        var key = Path.TrimEndingDirectorySeparator(projectDir);
        Task<HealthResult> run;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed.IsCancellationRequested, this);
            if (!_entries.TryGetValue(key, out var entry) || IsStale(entry))
            {
                entry = new Entry();
                var token = _disposed.Token;
                entry.Run = Task.Run(() => RunAndRecordAsync(key, entry, token), CancellationToken.None);
                _entries[key] = entry;
            }

            run = entry.Run;
        }

        // The run is shared, so a caller's cancellation ends only its wait; the run stays bounded by the runner.
        return run.WaitAsync(ct);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed.IsCancellationRequested)
            {
                return;
            }

            _disposed.Cancel();
            _entries.Clear();
        }

        _disposed.Dispose();
    }

    /// <summary>
    /// Where Squad resolved a project's team, for the root resolver (WB-055, spec 2.14 "Ask Squad").
    /// Only <see cref="HealthMetadata.ResolvedTeamRoot"/> and <see cref="HealthMetadata.ResolvedSquadDir"/>
    /// leave the health namespace, as untrusted hints the resolver checks (SEC-08); no message or
    /// check does (SEC-13).
    /// </summary>
    internal static ISquadTeamRootSource TeamRootSourceFor(ISquadHealthRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return new TeamRootSource(runner);
    }

    private bool IsStale(Entry entry)
    {
        if (!entry.Run.IsCompleted)
        {
            return false;
        }

        return !entry.Run.IsCompletedSuccessfully
            || entry.CompletedAt is not { } completed
            || _time.GetUtcNow() - completed >= CacheLifetime;
    }

    private async Task<HealthResult> RunAndRecordAsync(string projectDir, Entry entry, CancellationToken token)
    {
        var result = await RunCoreAsync(projectDir, token).ConfigureAwait(false);
        entry.CompletedAt = _time.GetUtcNow();
        Log(projectDir, result);
        return result;
    }

    private async Task<HealthResult> RunCoreAsync(string projectDir, CancellationToken token)
    {
        // Cancellation (only from Dispose) kills the tree and throws; it is not turned into a result.
        var versionRun = _cli.RunAsync(VersionArguments, projectDir, token);
        var healthRun = _cli.RunAsync(HealthArguments, projectDir, token);
        try
        {
            await Task.WhenAll(versionRun, healthRun).ConfigureAwait(false);
        }
        catch (Exception) when (healthRun.IsCompletedSuccessfully && !token.IsCancellationRequested)
        {
            // Only --version failed; the version is optional and the health result stands.
        }

        var health = await healthRun.ConfigureAwait(false);
        var version = versionRun.IsCompletedSuccessfully && await versionRun.ConfigureAwait(false) is { Outcome: ProcessOutcome.Exited, ExitCode: 0 } versionResult
            ? HealthReportParser.ParseVersion(versionResult.StdOut)
            : null;

        if (health.Outcome != ProcessOutcome.Exited)
        {
            return HealthResult.Unavailable(ReasonFor(health), version);
        }

        if (health.ExitCode is not (0 or 1))
        {
            return HealthResult.Unavailable(
                string.Create(CultureInfo.InvariantCulture, $"squad health exited with code {health.ExitCode}, which is not a health result."),
                version);
        }

        var report = HealthReportParser.Parse(health.StdOut, out var problem);
        if (report is null)
        {
            return HealthResult.Unavailable($"squad health returned a report that could not be read. {problem}", version);
        }

        return new HealthResult(true, null, version ?? report.CliVersion, report.OverallPass, report.Checks, report.Metadata);
    }

    /// <summary>The reason for each outcome other than <see cref="ProcessOutcome.Exited"/>, 1:1.</summary>
    private static string ReasonFor(ProcessRunResult result) => result.Outcome switch
    {
        ProcessOutcome.NotFound => HealthReportParser.Display(result.Reason ?? "The squad command was not found on PATH."),
        ProcessOutcome.Unavailable => HealthReportParser.Display(result.Reason ?? "The squad command cannot be started safely."),
        ProcessOutcome.TimedOut => "squad health did not finish within 10 seconds and was stopped.",
        ProcessOutcome.OutputTooLarge => "squad health wrote more than 1 MiB of output and was stopped.",
        ProcessOutcome.Crashed => "squad health ended abnormally.",
        ProcessOutcome.StartFailed => "The squad command could not be started.",
        _ => "squad health did not produce a report.",
    };

    private void Log(string projectDir, HealthResult result)
    {
        if (!result.Available)
        {
            LogUnavailable(_logger, projectDir, result.UnavailableReason!, null);
            return;
        }

        LogResult(_logger, projectDir, result.OverallPass, result.Checks.Count, null);
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            foreach (var check in result.Checks)
            {
                LogCheck(_logger, check.Id, check.Status, check.Message, null);
            }
        }
    }

    /// <summary>
    /// The state backend Squad reports for a project, for the backend-aware document provider
    /// (WB-054, spec 2.14 "Ask Squad"). Only <see cref="HealthMetadata.StateBackend"/>, a name that
    /// passed SEC-11, leaves the health namespace; no message, check or path does (SEC-13).
    /// </summary>
    internal static ISquadStateBackendSource StateBackendSourceFor(ISquadHealthRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        return new StateBackendSource(runner);
    }

    /// <summary>Squad's reported state backend, or null when health is unavailable or reports none.</summary>
    private sealed class StateBackendSource(ISquadHealthRunner runner) : ISquadStateBackendSource
    {
        public async Task<string?> ReadStateBackendAsync(string projectDirectory, CancellationToken ct)
        {
            var result = await runner.RunAsync(projectDirectory, ct).ConfigureAwait(false);
            return result.Metadata?.StateBackend;
        }
    }

    /// <summary>Squad's resolved team root and squad directory; both null when health is unavailable.</summary>
    private sealed class TeamRootSource(ISquadHealthRunner runner) : ISquadTeamRootSource
    {
        public async Task<(string? TeamRoot, string? SquadDirectory)> ReadTeamRootAsync(string projectDirectory, CancellationToken ct)
        {
            var metadata = (await runner.RunAsync(projectDirectory, ct).ConfigureAwait(false)).Metadata;
            return (metadata?.ResolvedTeamRoot, metadata?.ResolvedSquadDir);
        }
    }

    private sealed class Entry
    {
        public Task<HealthResult> Run { get; set; } = null!;

        public DateTimeOffset? CompletedAt { get; set; }
    }
}

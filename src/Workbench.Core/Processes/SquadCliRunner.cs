namespace Workbench.Core.Processes;

/// <summary>
/// Locates <c>squad</c> at each call and runs it through the bounded runner with Squad's bounds
/// (WB-049). A missing or unavailable CLI becomes a result, never an exception, and nothing is
/// started unless the locator says <see cref="SquadCliStatus.Found"/>.
/// </summary>
internal sealed class SquadCliRunner(ISquadCliLocator locator, IBoundedProcessRunner runner) : ISquadCliRunner
{
    /// <summary>How long one <c>squad</c> command may run.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>The most output read from one <c>squad</c> command: 1 MiB.</summary>
    public const int MaxOutputBytes = 1024 * 1024;

    public Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);

        var location = locator.Locate();
        return location switch
        {
            { Status: SquadCliStatus.Found, Path: { } path } =>
                runner.RunAsync(new ProcessRunRequest(path, arguments, workingDirectory, Timeout, MaxOutputBytes), cancellationToken),
            { Status: SquadCliStatus.Unavailable } =>
                Task.FromResult(ProcessRunResult.NotStarted(ProcessOutcome.Unavailable, location.Reason ?? "The squad command cannot be started safely.")),
            _ =>
                Task.FromResult(ProcessRunResult.NotStarted(ProcessOutcome.NotFound, location.Reason ?? SquadCliLocation.NotFound.Reason!)),
        };
    }
}

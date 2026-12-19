namespace Workbench.Core.Health;

/// <summary>
/// Runs <c>squad --version</c> and <c>squad health --json</c> for a project and parses the report
/// (WB-050, spec 2.10). Only the Squad tab calls it; session start never does.
/// </summary>
public interface ISquadHealthRunner
{
    /// <summary>
    /// The health of the project at <paramref name="projectDir"/> (an absolute path). A missing,
    /// unavailable, hanging or failing CLI gives a result with <see cref="HealthResult.Available"/>
    /// false, not an exception. Results are cached per project for a short time.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<HealthResult> RunAsync(string projectDir, CancellationToken ct);
}

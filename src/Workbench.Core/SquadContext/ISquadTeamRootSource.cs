namespace Workbench.Core.SquadContext;

/// <summary>
/// Where the root resolver (WB-055) asks where Squad resolved a project's team. The product's only
/// implementation reads <c>squad health --json</c> metadata through the health runner
/// (<c>SquadHealthRunner.TeamRootSourceFor</c>), so this namespace never names a health type (SEC-13).
/// </summary>
internal interface ISquadTeamRootSource
{
    /// <summary>
    /// Squad's <c>resolvedTeamRoot</c> and <c>resolvedSquadDir</c> for the project at
    /// <paramref name="projectDirectory"/> (an absolute path). Untrusted hints from
    /// repository-influenced output (SEC-08); each is null when Squad is unavailable or reports none.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<(string? TeamRoot, string? SquadDirectory)> ReadTeamRootAsync(string projectDirectory, CancellationToken ct);
}

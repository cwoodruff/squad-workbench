namespace Workbench.Core.SquadContext;

/// <summary>
/// Where the backend-aware document provider (WB-054) asks which state backend Squad reports for a
/// project. The product's only implementation reads <c>squad health --json</c> metadata through the
/// health runner (<c>SquadHealthRunner.StateBackendSourceFor</c>), so this namespace never names a
/// health type (SEC-13).
/// </summary>
internal interface ISquadStateBackendSource
{
    /// <summary>
    /// The <c>stateBackend</c> name Squad reports for the project at <paramref name="projectDirectory"/>
    /// (an absolute path), already checked against SEC-11; null when Squad is unavailable or reports none.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<string?> ReadStateBackendAsync(string projectDirectory, CancellationToken ct);
}

namespace Workbench.Core.SquadContext;

/// <summary>Squad's state backend names (spec 2.14), shared by the config reader and the backend-aware provider.</summary>
internal static class StateBackendNames
{
    /// <summary>
    /// The kind for a <c>stateBackend</c> name as Squad writes it (exact, ordinal). Any other name,
    /// including a different case, is <see cref="StateBackendKind.Other"/>: not local, so stale
    /// working-tree files are never shown as current (FR-17).
    /// </summary>
    public static StateBackendKind Parse(string? name) => name switch
    {
        "local" => StateBackendKind.Local,
        "orphan" => StateBackendKind.Orphan,
        "two-layer" => StateBackendKind.TwoLayer,
        "external-stub" => StateBackendKind.ExternalStub,
        _ => StateBackendKind.Other,
    };
}

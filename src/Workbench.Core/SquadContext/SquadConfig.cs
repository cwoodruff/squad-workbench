namespace Workbench.Core.SquadContext;

/// <summary>Whether <c>.squad/config.json</c> was read (WB-051).</summary>
public enum ConfigStatus
{
    /// <summary>There is no config file. Every value is unset and there is no warning.</summary>
    Absent,

    /// <summary>The file was read. Values Squad 2.0 defines are set; anything else was ignored.</summary>
    Read,

    /// <summary>The file could not be read or is not a JSON object. Nothing in it was used; a warning says so.</summary>
    Unreadable,

    /// <summary>The file was refused (SEC-07) and not read. Nothing in it was used; a warning says so.</summary>
    Refused,
}

/// <summary>Squad's <c>modelProfile</c> (spec 2.14).</summary>
public enum ModelProfile
{
    /// <summary><c>quality-first</c>.</summary>
    QualityFirst,

    /// <summary><c>balanced</c>.</summary>
    Balanced,

    /// <summary><c>economy</c>.</summary>
    Economy,

    /// <summary><c>hydrafusion</c>.</summary>
    Hydrafusion,
}

/// <summary>Squad's cost ceiling, <c>costPolicy.maxCategory</c> (spec 2.14).</summary>
public enum CostCategory
{
    /// <summary><c>lightweight</c>.</summary>
    Lightweight,

    /// <summary><c>versatile</c>.</summary>
    Versatile,

    /// <summary><c>powerful</c>.</summary>
    Powerful,
}

/// <summary>Squad's <c>stateBackend</c> (spec 2.14).</summary>
public enum StateBackendKind
{
    /// <summary><c>local</c>: decisions and history are the working-tree files.</summary>
    Local,

    /// <summary><c>orphan</c>: mutable state lives on a git ref.</summary>
    Orphan,

    /// <summary><c>two-layer</c>: mutable state lives on a git ref.</summary>
    TwoLayer,

    /// <summary><c>external-stub</c>.</summary>
    ExternalStub,

    /// <summary>A value Squad 2.0 does not define. Treated as not local; the value is never shown.</summary>
    Other,
}

/// <summary>
/// A typed, read-only view of <c>.squad/config.json</c> (WB-051, FR-15, FR-17, FR-18). Every name
/// in it passed SEC-11; every other value is one Squad 2.0 defines. Nothing unrecognized is kept.
/// </summary>
/// <param name="Status">Whether the file was read.</param>
/// <param name="DefaultModel"><c>defaultModel</c>, a SEC-11-valid model name, or null.</param>
/// <param name="AgentModelOverrides"><c>agentModelOverrides</c>: agent name to model name, both SEC-11-valid.</param>
/// <param name="ModelProfile"><c>modelProfile</c>, or null when absent or unrecognized.</param>
/// <param name="EconomyMode">The legacy <c>economyMode</c> boolean, or null.</param>
/// <param name="MaxCategory"><c>costPolicy.maxCategory</c> or <c>models.costPolicy.maxCategory</c>, or null when absent or unrecognized.</param>
/// <param name="Clients">
/// <c>clients</c>, the host slugs that pass SEC-11. Null means the key is absent (no hosts warning,
/// #57); an empty list means it is present with no usable slug.
/// </param>
/// <param name="StateBackend"><c>stateBackend</c>, or null when absent (Squad's default is local).</param>
/// <param name="TeamRoot"><c>teamRoot</c> as written. An untrusted hint for linked teams only (#55): never shown raw, never used as a path elsewhere.</param>
/// <param name="StateLocation"><c>stateLocation</c> as written. Untrusted, as <paramref name="TeamRoot"/>.</param>
/// <param name="ProjectKey"><c>projectKey</c> as written. Untrusted, as <paramref name="TeamRoot"/>.</param>
/// <param name="Warnings">What was ignored or refused, without the rejected values.</param>
public sealed record SquadConfig(
    ConfigStatus Status,
    string? DefaultModel,
    IReadOnlyDictionary<string, string> AgentModelOverrides,
    ModelProfile? ModelProfile,
    bool? EconomyMode,
    CostCategory? MaxCategory,
    IReadOnlyList<string>? Clients,
    StateBackendKind? StateBackend,
    string? TeamRoot,
    string? StateLocation,
    string? ProjectKey,
    IReadOnlyList<SquadWarning> Warnings)
{
    /// <summary>A config with the given status and warnings and nothing set.</summary>
    internal static SquadConfig Empty(ConfigStatus status, params IReadOnlyList<SquadWarning> warnings) =>
        new(status, null, EmptyOverrides, null, null, null, null, null, null, null, null, warnings);

    private static readonly IReadOnlyDictionary<string, string> EmptyOverrides =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
}

/// <summary>Reads a project's Squad configuration (WB-051).</summary>
public interface ISquadConfigReader
{
    /// <summary>
    /// Reads <c>config.json</c> in <paramref name="root"/>'s squad directory. Never throws for the
    /// file's content or for a file that cannot be read: an absent, unreadable or refused file is
    /// reported in <see cref="SquadConfig.Status"/>, so the rest of the Squad tab keeps working.
    /// </summary>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct);
}

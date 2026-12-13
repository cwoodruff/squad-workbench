namespace Workbench.Core.SquadContext;

/// <summary>Where an agent or model name in an <see cref="AgentSelection"/> came from (WB-023).</summary>
internal enum SelectionSource
{
    /// <summary>Nothing chose it: the runtime's default applies.</summary>
    Default = 0,

    /// <summary>The user chose it for this session.</summary>
    Explicit = 1,

    /// <summary>The repository's <c>.squad-workbench.json</c> chose it.</summary>
    ProjectFile = 2,

    /// <summary>The folder is a Squad project, so the <c>squad</c> agent is requested (FR-02).</summary>
    SquadDetected = 3,
}

/// <summary>
/// The agent and model to request, after the WB-023 precedence: the user's explicit choice, then
/// the project file, then Squad detection (agent only), then the runtime's default. Every name in
/// it has passed <see cref="Runtime.RuntimeNames"/> (SEC-11); a name that failed is not here but
/// is reported in <see cref="Warnings"/>.
/// </summary>
/// <param name="Agent">The agent to request, or null for the runtime's default.</param>
/// <param name="AgentSource">Where <paramref name="Agent"/> came from.</param>
/// <param name="Model">The model to request, or null for the runtime's default.</param>
/// <param name="ModelSource">
/// Where <paramref name="Model"/> came from. Never <see cref="SelectionSource.SquadDetected"/>.
/// </param>
/// <param name="Warnings">What was ignored and why, in the order it was found.</param>
internal sealed record AgentSelection(
    string? Agent,
    SelectionSource AgentSource,
    string? Model,
    SelectionSource ModelSource,
    IReadOnlyList<SelectionWarning> Warnings)
{
    /// <summary>The agent a Squad project requests (spec 2.13, FR-02).</summary>
    public const string SquadAgent = "squad";
}

namespace Workbench.Core.SquadContext;

/// <summary>What the user chose when starting a session (FR-01).</summary>
/// <param name="ChosenFolder">The folder the session will run in. Must be fully qualified.</param>
/// <param name="Agent">The agent the user chose, or null for automatic.</param>
/// <param name="Model">The model the user chose, or null for automatic.</param>
internal sealed record ProjectDetectionRequest(string ChosenFolder, string? Agent = null, string? Model = null);

/// <summary>The result of <see cref="IProjectDetector.DetectAsync"/>.</summary>
/// <param name="Project">The folder, its repository root and whether it is a Squad project.</param>
/// <param name="Selection">The agent and model to request.</param>
internal sealed record ProjectDetection(ProjectInfo Project, AgentSelection Selection);

/// <summary>
/// Decides whether a folder is a Squad project and which agent and model to request for it
/// (WB-023, spec 2.14, FR-01, FR-02, SEC-11, SEC-14).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>The repository root is the nearest ancestor, or the folder itself, that
/// holds a <c>.git</c> directory or file (worktrees count).</description></item>
/// <item><description>The walk for Squad markers covers the folder and its ancestors up to the
/// repository root; with no repository, only the folder itself.</description></item>
/// <item><description>The user's home directory is never matched as an ancestor, neither as a
/// repository root nor for a marker, and the walk never goes above it.</description></item>
/// <item><description><c>.squad-workbench.json</c> is read only from the repository root, or from
/// the folder itself when there is no repository. It may set <c>agent</c> and <c>model</c>
/// only.</description></item>
/// <item><description>Nothing is resolved against the process's current directory.</description></item>
/// </list>
/// </remarks>
internal interface IProjectDetector
{
    /// <summary>Detects the project and selects the agent and model.</summary>
    /// <exception cref="ArgumentException">The chosen folder is not fully qualified.</exception>
    /// <exception cref="DirectoryNotFoundException">The chosen folder does not exist.</exception>
    public Task<ProjectDetection> DetectAsync(ProjectDetectionRequest request, CancellationToken ct);
}

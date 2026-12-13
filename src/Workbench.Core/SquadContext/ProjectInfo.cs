using Workbench.Core.Sessions;

namespace Workbench.Core.SquadContext;

/// <summary>What <see cref="IProjectDetector"/> found about the folder a session will run in.</summary>
/// <param name="WorkingDirectory">The chosen folder as a real path (every link resolved).</param>
/// <param name="RepositoryRoot">
/// The nearest ancestor (or the folder itself) that holds a <c>.git</c> directory or file, below
/// the user's home directory; null when there is none.
/// </param>
/// <param name="Kind">Whether the folder belongs to a Squad project.</param>
/// <param name="SquadMarkerDirectory">
/// The directory that holds the Squad marker (<c>.squad/</c> or
/// <c>.github/agents/squad.agent.md</c>); null for a plain project.
/// </param>
internal sealed record ProjectInfo(
    string WorkingDirectory,
    string? RepositoryRoot,
    ProjectKind Kind,
    string? SquadMarkerDirectory);

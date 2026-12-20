namespace Workbench.Core.SquadContext;

/// <summary>Where a <see cref="SquadRoot"/> came from.</summary>
public enum SquadRootSource
{
    /// <summary>The opened project's own <c>.squad/</c>.</summary>
    ProjectLocal,

    /// <summary>A linked team followed because the user's own setting allows it (SEC-08, WB-055).</summary>
    LinkedFollowed,
}

/// <summary>
/// The folders the Squad tab may read from (WB-051, SEC-07). Every file read for the tab is
/// resolved with realpath and must stay inside <see cref="AcceptedRoot"/>.
/// </summary>
/// <param name="ProjectDirectory">The project folder, which holds <c>.github/agents/squad.agent.md</c>.</param>
/// <param name="AcceptedRoot">A real path (every link resolved). Nothing outside it is read.</param>
/// <param name="SquadDirectory">
/// The squad directory, as a path under <see cref="AcceptedRoot"/> that is not yet resolved: a link
/// in it is followed only when the result stays inside the accepted root.
/// </param>
/// <param name="Source">Whether this is the project's own squad directory or a followed linked team.</param>
public sealed record SquadRoot(string ProjectDirectory, string AcceptedRoot, string SquadDirectory, SquadRootSource Source)
{
    /// <summary>The squad directory's name in a project.</summary>
    public const string SquadDirectoryName = ".squad";

    /// <summary>
    /// For a followed root (WB-055, risk 9), the team folder's identity when it passed the
    /// resolver's checks. Every read checks the folder against it again; a root without it is not
    /// read as a followed root. Null for a project-local root.
    /// </summary>
    internal FileIdentity? FollowedIdentity { get; init; }

    /// <summary>
    /// The root for a local Squad project: the folder that holds the Squad marker, as a real path,
    /// is both the project directory and the accepted root, and the squad directory is its
    /// <c>.squad/</c>. A <c>.squad</c> that is a link out of that folder is therefore refused.
    /// </summary>
    /// <remarks>
    /// Internal (#250): the App gets its root from <see cref="ISquadRootResolver"/>, which decides
    /// between this and a linked root. <c>CoreAppSurfaceTests.ForLocalProjectStaysInternal</c> pins it.
    /// </remarks>
    /// <exception cref="ArgumentException">The project is not a Squad project.</exception>
    internal static SquadRoot ForLocalProject(ProjectInfo project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.SquadMarkerDirectory is not { } marker || !Path.IsPathFullyQualified(marker))
        {
            throw new ArgumentException("The project has no Squad marker directory.", nameof(project));
        }

        var accepted = RealPath.Resolve(marker);
        return new SquadRoot(accepted, accepted, Path.Combine(accepted, SquadDirectoryName), SquadRootSource.ProjectLocal);
    }
}

namespace Workbench.Core.SquadContext;

/// <summary>Where a project's Squad state is read from (WB-055, decision 1f).</summary>
public abstract record SquadRootResolution
{
    private SquadRootResolution()
    {
    }

    /// <summary>The team is the project's own <c>.squad/</c>.</summary>
    /// <param name="Root">The project's root (<see cref="SquadRootSource.ProjectLocal"/>).</param>
    public sealed record Local(SquadRoot Root) : SquadRootResolution;

    /// <summary>The team is linked from outside the project folder (SEC-08).</summary>
    /// <param name="Followed">
    /// The linked team's root (<see cref="SquadRootSource.LinkedFollowed"/>) when the user's
    /// "Follow external Squad state" setting is on and the linked folder passed every check; null
    /// when nothing outside the project may be read.
    /// </param>
    /// <param name="Explanation">A plain-text sentence for the user (SEC-10). It never contains the linked path.</param>
    public sealed record Linked(SquadRoot? Followed, string Explanation) : SquadRootResolution;
}

/// <summary>Decides where the Squad tab reads a project's Squad state from (WB-055, SEC-08).</summary>
public interface ISquadRootResolver
{
    /// <summary>
    /// Where <paramref name="project"/>'s Squad team lives. A team outside the project is followed
    /// only when the user's own setting allows it; nothing in the repository can turn that on.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="project"/> is not a Squad project.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="ct"/> was cancelled.</exception>
    public Task<SquadRootResolution> ResolveAsync(ProjectInfo project, CancellationToken ct);
}

/// <summary>
/// The <see cref="ISquadRootResolver"/> (WB-055, SEC-08, risk 9).
/// </summary>
/// <remarks>
/// <list type="number">
/// <item><description>Where Squad put the team comes from <c>squad health --json</c> metadata
/// (<c>resolvedTeamRoot</c>, <c>resolvedSquadDir</c>), spec 2.14 "Ask Squad". Without it, a
/// <c>teamRoot</c> in the project's <c>config.json</c> still marks the team as linked, but its path is
/// never resolved here (no copy of Squad's resolver).</description></item>
/// <item><description>The team is local when the reported squad directory, with every link
/// resolved, is inside the project. Otherwise it is linked.</description></item>
/// <item><description>A linked team is followed only when the user's "Follow external Squad state"
/// setting, read from the user settings store at each call, is on. A setting that cannot be read
/// counts as off.</description></item>
/// <item><description>Even then the linked root is refused when it is not an existing folder, is a
/// file system or volume root, the user's home or an ancestor of it, or when the squad directory is
/// not a plain path below it. A refusal reads nothing outside the project.</description></item>
/// <item><description>Root, home and ancestor are decided by file identity
/// (<see cref="FileIdentity"/>), not by spelling, so another name for the same folder (a macOS
/// firmlink such as <c>/System/Volumes/Data/Users</c>, a Windows <c>\\?\</c> or UNC form, an 8.3
/// name, a trailing dot) is refused too. An identity that cannot be read counts as too broad.</description></item>
/// <item><description>A followed root is the linked team folder, as a real path, as both project
/// directory and accepted root, so every reader keeps SEC-07 confinement inside it.</description></item>
/// <item><description>A followed root carries the team folder's identity as it was checked. It is
/// checked again at every read: <see cref="ConfinedFile"/> refuses a root that no longer resolves to
/// itself (the folder was swapped for a link), and <see cref="IsStillFollowable"/> refuses one whose
/// identity changed or that is now too broad.</description></item>
/// </list>
/// </remarks>
internal sealed class SquadRootResolver : ISquadRootResolver, ILinkedRootResolver
{
    /// <summary>The setting's name as the user sees it.</summary>
    public const string SettingName = "Follow external Squad state";

    internal const string SettingOffExplanation =
        "This project's Squad team is linked from a folder outside the project, so it is not read. To show it, turn on the \"" + SettingName + "\" setting.";

    internal const string FollowedExplanation =
        "This project's Squad team is linked from a folder outside the project. It is shown because the \"" + SettingName + "\" setting is on.";

    internal const string NoSquadExplanation =
        "This project's Squad team is linked from a folder outside the project, and the Squad CLI is not available to say where it is, so it is not read. The \"" + SettingName + "\" setting is on.";

    internal const string UnusableExplanation =
        "This project's Squad team is linked from a folder outside the project, but Squad reported a location that cannot be used, so it is not read. The \"" + SettingName + "\" setting is on.";

    internal const string ChangedExplanation =
        "This project's Squad team is linked from a folder outside the project that changed after it was checked, so it is not read until it is checked again.";

    internal const string TooBroadExplanation =
        "This project's Squad team is linked from a folder that is the whole disk, your home folder or a folder above it, so it is not read even though the \"" + SettingName + "\" setting is on.";

    private readonly ISquadTeamRootSource _teamRootSource;
    private readonly ISquadConfigReader _configReader;
    private readonly ISquadFollowSetting _setting;
    private readonly IFolderIdentities _folders;

    /// <param name="teamRootSource">Where Squad resolved the team.</param>
    /// <param name="configReader">Reads the project's own <c>config.json</c>.</param>
    /// <param name="setting">The user's setting; an exception counts as off.</param>
    /// <param name="folders">The user's home folder (never followed, nor any folder above it) and folder identities.</param>
    public SquadRootResolver(ISquadTeamRootSource teamRootSource, ISquadConfigReader configReader, ISquadFollowSetting setting, IFolderIdentities folders)
    {
        ArgumentNullException.ThrowIfNull(teamRootSource);
        ArgumentNullException.ThrowIfNull(configReader);
        ArgumentNullException.ThrowIfNull(setting);
        ArgumentNullException.ThrowIfNull(folders);
        _teamRootSource = teamRootSource;
        _configReader = configReader;
        _setting = setting;
        _folders = folders;
    }

    /// <inheritdoc />
    public Task<SquadRootResolution> ResolveAsync(ProjectInfo project, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(project);
        ct.ThrowIfCancellationRequested();
        return ResolveAsync(SquadRoot.ForLocalProject(project), ct);
    }

    /// <inheritdoc />
    public async Task<SquadRootResolution> ResolveAsync(SquadRoot local, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(local);
        var (teamHint, squadHint) = await ReadHintsAsync(local, ct).ConfigureAwait(false);

        if (teamHint is null && squadHint is null)
        {
            var config = await _configReader.ReadAsync(local, ct).ConfigureAwait(false);
            if (config.TeamRoot is null)
            {
                return new SquadRootResolution.Local(local);
            }

            return new SquadRootResolution.Linked(null, Follow() ? NoSquadExplanation : SettingOffExplanation);
        }

        teamHint ??= Path.GetDirectoryName(squadHint);
        squadHint ??= Path.Combine(teamHint!, SquadRoot.SquadDirectoryName);

        // RealPath refuses (ArgumentException) a hint that is missing or not fully qualified: nothing
        // is resolved against the current directory.
        string squadReal;
        string teamReal;
        try
        {
            squadReal = RealPath.Resolve(squadHint);
            teamReal = RealPath.Resolve(teamHint!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Refused(UnusableExplanation);
        }

        if (ConfinedFile.IsInside(squadReal, local.AcceptedRoot))
        {
            return new SquadRootResolution.Local(local);
        }

        if (!Follow())
        {
            return new SquadRootResolution.Linked(null, SettingOffExplanation);
        }

        if (!Directory.Exists(teamReal))
        {
            return new SquadRootResolution.Linked(null, UnusableExplanation);
        }

        if (FollowableIdentity(teamReal) is not { } identity)
        {
            return new SquadRootResolution.Linked(null, TooBroadExplanation);
        }

        if (!SquadPaths.TryUnder(teamHint!, squadHint, [], out var segments))
        {
            return new SquadRootResolution.Linked(null, UnusableExplanation);
        }

        var squadDirectory = segments.Length == 0 ? teamReal : Path.Combine([teamReal, .. segments]);
        var followed = new SquadRoot(teamReal, teamReal, squadDirectory, SquadRootSource.LinkedFollowed) { FollowedIdentity = identity };
        return new SquadRootResolution.Linked(followed, FollowedExplanation);

        SquadRootResolution Refused(string explanation) =>
            new SquadRootResolution.Linked(null, Follow() ? explanation : SettingOffExplanation);
    }

    private async Task<(string? TeamRoot, string? SquadDirectory)> ReadHintsAsync(SquadRoot local, CancellationToken ct)
    {
        try
        {
            return await _teamRootSource.ReadTeamRootAsync(local.ProjectDirectory, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The health runner was shut down under this call: Squad is unavailable.
            return (null, null);
        }
        catch (ObjectDisposedException)
        {
            // The health runner is already shut down: as above.
            return (null, null);
        }
    }

    /// <inheritdoc />
    public bool IsStillFollowable(SquadRoot followed)
    {
        ArgumentNullException.ThrowIfNull(followed);

        // Only a root this resolver handed out carries the identity that passed the checks.
        if (followed.FollowedIdentity is not { } pinned)
        {
            return false;
        }

        // The identity follows links, so a folder swapped for a link reads as its target.
        return FollowableIdentity(followed.AcceptedRoot) is { } now && now == pinned;
    }

    /// <summary>The user's setting, from the user settings store only. Fails closed.</summary>
    private bool Follow()
    {
        try
        {
            return _setting.FollowExternalSquadState;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>
    /// The identity of <paramref name="realPath"/> when it may be followed; null when it is a file
    /// system or volume root, the user's home, or an ancestor of it (risk 9). Decided by spelling
    /// first, then by file identity, so another name for the same folder is caught. Any identity
    /// that cannot be read counts as too broad.
    /// </summary>
    private FileIdentity? FollowableIdentity(string realPath)
    {
        var home = ResolveHome(_folders.HomeDirectory);
        if (RealPath.AreSame(realPath, Path.GetPathRoot(realPath) ?? realPath)
            || (home is not null && ConfinedFile.IsInside(home, realPath)))
        {
            return null;
        }

        if (_folders.Of(realPath) is not { } candidate)
        {
            return null;
        }

        // A volume root: its parent is the same folder or on another volume (a mount point, or the
        // macOS data volume at /System/Volumes/Data).
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(realPath)) is not { } parent
            || _folders.Of(parent) is not { } above
            || above == candidate
            || above.Volume != candidate.Volume)
        {
            return null;
        }

        // The user's home and every folder above it, by identity.
        for (var folder = home; folder is not null; folder = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(folder)))
        {
            if (_folders.Of(folder) is not { } id || id == candidate)
            {
                return null;
            }
        }

        return candidate;
    }

    private static string? ResolveHome(string? home)
    {
        if (string.IsNullOrEmpty(home) || !Path.IsPathFullyQualified(home))
        {
            return null;
        }

        try
        {
            return RealPath.Resolve(home);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Path.GetFullPath(home);
        }
    }
}

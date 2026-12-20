using Microsoft.Extensions.Options;
using Workbench.Core.Settings;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The user's "Follow external Squad state" setting, for the root resolver (WB-055, SEC-08). Read
/// from the user's settings store only, never from a repository.
/// </summary>
internal interface ISquadFollowSetting
{
    /// <summary>The setting as it is now. Throws when it cannot be read; the resolver treats that as off.</summary>
    public bool FollowExternalSquadState { get; }
}

/// <summary>What the root resolver needs to know about folders for risk 9: the user's home, and which folder a path names.</summary>
internal interface IFolderIdentities
{
    /// <summary>The user's home folder. Null or relative means none is known.</summary>
    public string? HomeDirectory { get; }

    /// <summary>The identity of what <paramref name="path"/> names, following links; null when it cannot be read.</summary>
    public FileIdentity? Of(string path);
}

/// <summary>What the linked-team document decorator asks the root resolver (WB-055).</summary>
internal interface ILinkedRootResolver
{
    /// <summary>Where the team of the project with the local root <paramref name="local"/> lives.</summary>
    public Task<SquadRootResolution> ResolveAsync(SquadRoot local, CancellationToken ct);

    /// <summary>
    /// Whether <paramref name="followed"/>, a root this resolver handed out, still names the folder
    /// that passed its checks, and that folder still passes them (risk 9, checked at every read).
    /// </summary>
    public bool IsStillFollowable(SquadRoot followed);
}

/// <summary>The product's <see cref="ISquadFollowSetting"/>: the user's settings store, through the options monitor.</summary>
internal sealed class UserSquadFollowSetting(IOptionsMonitor<WorkbenchSettings> settings) : ISquadFollowSetting
{
    /// <inheritdoc />
    public bool FollowExternalSquadState => settings.CurrentValue.FollowExternalSquadState;
}

/// <summary>The product's <see cref="IFolderIdentities"/>: the current user's home and <see cref="FileIdentity.Of"/>.</summary>
internal sealed class SystemFolderIdentities : IFolderIdentities
{
    /// <summary>The one instance.</summary>
    public static SystemFolderIdentities Instance { get; } = new();

    /// <inheritdoc />
    public string? HomeDirectory => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <inheritdoc />
    public FileIdentity? Of(string path) => FileIdentity.Of(path);
}

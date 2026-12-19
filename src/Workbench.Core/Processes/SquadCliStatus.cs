namespace Workbench.Core.Processes;

/// <summary>Whether <c>squad</c> was found and can be started.</summary>
internal enum SquadCliStatus
{
    /// <summary>Found at <see cref="SquadCliLocation.Path"/>, and safe to start.</summary>
    Found,

    /// <summary>No <c>squad</c> on any absolute <c>PATH</c> entry.</summary>
    NotFound,

    /// <summary>A <c>squad</c> exists but cannot be started safely; <see cref="SquadCliLocation.Reason"/> says why.</summary>
    Unavailable,
}

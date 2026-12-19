namespace Workbench.Core.Processes;

/// <summary>The locator's answer. <see cref="Path"/> is absolute and real (every link resolved) when <see cref="Status"/> is <see cref="SquadCliStatus.Found"/>.</summary>
/// <param name="Status">Found, not found, or unavailable.</param>
/// <param name="Path">The real path of the executable to start; null unless found.</param>
/// <param name="Kind">What kind of file was found, or rejected.</param>
/// <param name="Reason">Why it is not found or unavailable; names a file name at most, never a full path.</param>
internal sealed record SquadCliLocation(SquadCliStatus Status, string? Path, ExecutableKind Kind, string? Reason)
{
    public static SquadCliLocation NotFound { get; } =
        new(SquadCliStatus.NotFound, null, ExecutableKind.Other, "The squad command was not found on PATH.");
}

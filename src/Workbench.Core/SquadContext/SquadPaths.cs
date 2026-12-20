namespace Workbench.Core.SquadContext;

/// <summary>
/// Turns a folder of a <see cref="SquadRoot"/> into the segments <see cref="ConfinedFile"/> reads
/// under the accepted root (WB-051, WB-052, WB-053). Shared so every Squad reader builds its path
/// the same way.
/// </summary>
internal static class SquadPaths
{
    /// <summary>The segments from the squad directory's accepted root to the squad directory, then <paramref name="tail"/>.</summary>
    public static bool TryUnderSquadDirectory(SquadRoot root, IReadOnlyList<string> tail, out string[] segments)
    {
        ArgumentNullException.ThrowIfNull(root);
        return TryUnder(root.AcceptedRoot, root.SquadDirectory, tail, out segments);
    }

    /// <summary>The segments from the accepted root to the project directory, then <paramref name="tail"/>.</summary>
    public static bool TryUnderProjectDirectory(SquadRoot root, IReadOnlyList<string> tail, out string[] segments)
    {
        ArgumentNullException.ThrowIfNull(root);
        return TryUnder(root.AcceptedRoot, root.ProjectDirectory, tail, out segments);
    }

    /// <summary>
    /// The segments from <paramref name="acceptedRoot"/> to <paramref name="directory"/>, followed by
    /// <paramref name="tail"/>. False when either path is not fully qualified or the directory is
    /// not under the accepted root at all, and when any segment is not a plain name
    /// (<see cref="ConfinedFile.IsPlainSegment"/>: a drive or stream colon, a control character, and
    /// so on); nothing is then read. A folder with such a name between a linked team's root and its
    /// squad directory is therefore refused rather than reaching <see cref="ConfinedFile"/>, which
    /// would throw (#234 advisory A2, WB-055). A segment taken from a repository (a member id) must
    /// still pass SEC-11 first.
    /// </summary>
    public static bool TryUnder(string acceptedRoot, string directory, IReadOnlyList<string> tail, out string[] segments)
    {
        ArgumentNullException.ThrowIfNull(tail);
        segments = [];
        if (string.IsNullOrEmpty(acceptedRoot) || string.IsNullOrEmpty(directory)
            || !Path.IsPathFullyQualified(acceptedRoot) || !Path.IsPathFullyQualified(directory))
        {
            return false;
        }

        var relative = Path.GetRelativePath(acceptedRoot, directory);
        if (Path.IsPathRooted(relative))
        {
            return false;
        }

        var parts = relative == "."
            ? []
            : relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        string[] all = [.. parts, .. tail];
        if (!all.All(ConfinedFile.IsPlainSegment))
        {
            return false;
        }

        segments = all;
        return true;
    }
}

namespace Workbench.Core.SquadContext;

/// <summary>
/// Resolves an absolute path to its real path: every symbolic link (or junction) along it is
/// followed, and <c>.</c> and <c>..</c> are applied to the resolved directory, as POSIX
/// <c>realpath</c> does. Nothing is resolved against the current directory.
/// </summary>
internal static class RealPath
{
    /// <summary>The most links followed for one path, as the usual ELOOP limit.</summary>
    private const int MaxLinks = 40;

    private static readonly char[] Separators = [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar];

    /// <summary>
    /// How paths are compared on this system: case-insensitive on Windows and macOS (their
    /// default file systems), ordinal on Linux.
    /// </summary>
    public static StringComparison Comparison { get; } =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>Resolves <paramref name="path"/>, which must be fully qualified.</summary>
    /// <exception cref="ArgumentException">The path is not fully qualified.</exception>
    /// <exception cref="IOException">The path has more than 40 links, or a loop.</exception>
    public static string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!Path.IsPathFullyQualified(path))
        {
            throw new ArgumentException("The path must be fully qualified; nothing is resolved against the current directory.", nameof(path));
        }

        var links = 0;
        return Resolve(path, ref links);
    }

    /// <summary>Whether two real paths name the same directory.</summary>
    public static bool AreSame(string left, string right) =>
        string.Equals(Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right), Comparison);

    private static string Resolve(string path, ref int links)
    {
        var root = Path.GetPathRoot(path)!;
        var current = root;

        foreach (var segment in path[root.Length..].Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                current = Path.GetDirectoryName(current) ?? current;
                continue;
            }

            var next = Path.Combine(current, segment);
            var target = new FileInfo(next).LinkTarget;
            if (target is null)
            {
                current = next;
                continue;
            }

            if (++links > MaxLinks)
            {
                throw new IOException("Too many symbolic links while resolving a path.");
            }

            // A relative target is relative to the directory that holds the link.
            current = Resolve(Path.IsPathFullyQualified(target) ? target : Path.Combine(current, target), ref links);
        }

        return current;
    }
}

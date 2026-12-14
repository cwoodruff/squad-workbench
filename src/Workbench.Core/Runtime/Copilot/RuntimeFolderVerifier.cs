using System.Security.Cryptography;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// The strict launch-time check of the runtime folder against the embedded manifest (ADR-0004
/// requirement 2): every file present, unchanged, and nothing else, at every depth.
/// </summary>
internal static class RuntimeFolderVerifier
{
    private const int MaxReported = 10;

    /// <summary>
    /// Compares <paramref name="folder"/> with <paramref name="manifest"/>. An empty result means it
    /// matches. A symbolic link, junction or other reparse point is reported and never followed; a
    /// directory no manifest path needs (an empty one too) is extra; paths are compared ordinally
    /// and case-sensitively, and only the platform's own directory separator becomes <c>/</c>.
    /// </summary>
    public static IReadOnlyList<string> Verify(string folder, RuntimeManifest manifest)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(manifest);

        var problems = new List<string>();
        var root = new DirectoryInfo(folder);
        if (!root.Exists)
        {
            return [$"the runtime folder is missing: {folder}"];
        }

        if (IsLink(root))
        {
            return [$"the runtime folder is a symbolic link or reparse point: {folder}"];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var neededDirectories = manifest.Directories();
        Walk(root, string.Empty, manifest, neededDirectories, seen, problems);

        foreach (var path in manifest.Entries.Keys.Order(StringComparer.Ordinal))
        {
            if (!seen.Contains(path))
            {
                problems.Add($"missing file: {path}");
            }
        }

        return problems;
    }

    /// <summary>The refusal text for a non-empty result: the first causes, bounded.</summary>
    public static string Describe(IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);

        var shown = string.Join("; ", problems.Take(MaxReported));
        return problems.Count > MaxReported ? $"{shown}; and {problems.Count - MaxReported} more" : shown;
    }

    private static void Walk(
        DirectoryInfo directory,
        string prefix,
        RuntimeManifest manifest,
        IReadOnlySet<string> neededDirectories,
        HashSet<string> seen,
        List<string> problems)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos().OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            var relative = prefix.Length == 0 ? entry.Name : prefix + "/" + entry.Name;
            relative = Path.DirectorySeparatorChar == '/' ? relative : relative.Replace(Path.DirectorySeparatorChar, '/');

            if (IsLink(entry))
            {
                problems.Add($"link in the runtime folder (not followed): {relative}");
                continue;
            }

            if (entry is DirectoryInfo child)
            {
                if (!neededDirectories.Contains(relative))
                {
                    problems.Add($"extra directory: {relative}");
                    continue;
                }

                Walk(child, relative, manifest, neededDirectories, seen, problems);
                continue;
            }

            if (!manifest.Entries.TryGetValue(relative, out var expected))
            {
                problems.Add($"extra file: {relative}");
                continue;
            }

            if (!seen.Add(relative))
            {
                problems.Add($"extra file (maps to the same manifest path as another entry): {relative}");
                continue;
            }

            CheckContent((FileInfo)entry, expected, problems);
        }
    }

    private static void CheckContent(FileInfo file, ManifestEntry expected, List<string> problems)
    {
        try
        {
            string actual;
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
            {
                if (expected.Algorithm == RuntimeManifest.Sha256)
                {
                    actual = Convert.ToHexStringLower(SHA256.HashData(stream));
                }
                else
                {
                    using var memory = new MemoryStream();
                    stream.CopyTo(memory);
                    actual = RuntimeManifest.Hash(expected.Algorithm, memory.ToArray());
                }
            }

            if (!string.Equals(actual, expected.Hex, StringComparison.Ordinal))
            {
                problems.Add($"changed file: {expected.Path}");
            }
        }
        catch (InvalidDataException)
        {
            problems.Add($"changed file (not valid UTF-8): {expected.Path}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problems.Add($"unreadable file: {expected.Path}");
        }
    }

    private static bool IsLink(FileSystemInfo entry) =>
        entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint);
}

// Inline MSBuild tasks for the Copilot runtime integrity checks (WB-024b, ADR-0004 requirements 1 to 6).
// Compiled by RoslynCodeTaskFactory from CopilotRuntime.targets; not part of any product assembly.
// Every task reports names and paths only. None reads or logs the value of an environment variable
// or a global property, because such a value can be a credential.
// RoslynCodeTaskFactory compiles this file against .NET Standard 2.0 reference assemblies.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Requirement 3: fails when a refused name is set in the environment or as a global property.
/// Names are compared without regard to case on every platform.
/// </summary>
public sealed class WorkbenchCheckCopilotBuildInputs : Task
{
    /// <summary>Name prefixes refused in the environment and as global properties.</summary>
    [Required]
    public string[] RefusedPrefixes { get; set; } = Array.Empty<string>();

    /// <summary>Exact names refused in the environment and as global properties.</summary>
    public string[] RefusedNames { get; set; } = Array.Empty<string>();

    /// <summary>Exact names refused in the environment only.</summary>
    public string[] RefusedEnvironmentNames { get; set; } = Array.Empty<string>();

    /// <summary>Global properties allowed although they match a refused prefix.</summary>
    public string[] AllowedGlobalNames { get; set; } = Array.Empty<string>();

    public override bool Execute()
    {
        var environmentNames = new List<string>();
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            var name = entry.Key as string ?? string.Empty;
            if (IsRefused(name) || Contains(RefusedEnvironmentNames, name))
            {
                environmentNames.Add(name);
            }
        }

        var globalNames = new List<string>();
        if (BuildEngine is IBuildEngine6 engine)
        {
            foreach (var name in engine.GetGlobalProperties().Keys)
            {
                if (IsRefused(name) && !Contains(AllowedGlobalNames, name))
                {
                    globalNames.Add(name);
                }
            }
        }
        else
        {
            Log.LogError(null, "WBRT003", null, null, 0, 0, 0, 0,
                "Copilot runtime check: this MSBuild host does not expose global properties (IBuildEngine6), so refused global properties cannot be checked (WB-024b).");
        }

        if (environmentNames.Count > 0)
        {
            Log.LogError(null, "WBRT001", null, null, 0, 0, 0, 0,
                "Copilot runtime check: refused environment variable(s) set: {0}. Unset them and build again. Any Copilot* or _Copilot* name (any case, including COPILOT_CLI_DOWNLOAD_BASE_URL), "
                + "IntermediateOutputPath, BaseIntermediateOutputPath and the listed import overrides change which runtime the build downloads or copies (ADR-0004 requirement 3, WB-024b). Values are never read or shown.",
                string.Join(", ", environmentNames.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));
        }

        if (globalNames.Count > 0)
        {
            Log.LogError(null, "WBRT002", null, null, 0, 0, 0, 0,
                "Copilot runtime check: refused global propert(ies) set: {0}. Remove them from the command line, response files or the calling build (ADR-0004 requirements 3 and 4, WB-024b). Values are never read or shown.",
                string.Join(", ", globalNames.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)));
        }

        return !Log.HasLoggedErrors;
    }

    private bool IsRefused(string name) =>
        RefusedPrefixes.Any(prefix => prefix.Length > 0 && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || Contains(RefusedNames, name);

    private static bool Contains(string[] names, string name) =>
        names.Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The pre-fetched binary source: makes sure the runtime archive for one platform is in the shared
/// archive cache and matches its committed SHA-256. Holds a lock file so parallel project builds
/// download it once. An archive already in the cache that does not match is an error, not replaced.
/// </summary>
public sealed class WorkbenchFetchCopilotArchive : Task
{
    [Required]
    public string Url { get; set; } = string.Empty;

    [Required]
    public string ArchivePath { get; set; } = string.Empty;

    [Required]
    public string ExpectedSha256 { get; set; } = string.Empty;

    /// <summary>
    /// The deadline for the whole download: the request, the headers and every read of the body.
    /// HttpClient.Timeout alone would not cover the body once the headers have arrived.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 600;

    public override bool Execute()
    {
        var directory = Path.GetDirectoryName(ArchivePath)!;
        Directory.CreateDirectory(directory);
        var lockPath = Path.Combine(directory, ".lock");

        using var lockStream = AcquireLock(lockPath);
        if (lockStream is null)
        {
            Log.LogError(null, "WBRT021", null, null, 0, 0, 0, 0,
                "Copilot runtime check: timed out waiting for the archive cache lock {0} (WB-024b).", lockPath);
            return false;
        }

        if (File.Exists(ArchivePath))
        {
            var actual = Sha256Of(ArchivePath);
            if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.LogError(null, "WBRT020", null, null, 0, 0, 0, 0,
                    "Copilot runtime check: the cached archive {0} has SHA-256 {1}, but build/copilot-runtime/archives.sha256 commits {2}. Delete the file to fetch it again (WB-024b).",
                    ArchivePath, actual, ExpectedSha256.ToLowerInvariant());
                return false;
            }

            return true;
        }

        var temporary = ArchivePath + "." + Guid.NewGuid().ToString("N") + ".download";
        var timeout = TimeSpan.FromSeconds(TimeoutSeconds > 0 ? TimeoutSeconds : 600);
        using var deadline = new CancellationTokenSource(timeout);
        try
        {
            Log.LogMessage(MessageImportance.High, "Fetching {0}", Url);
            using (var client = new HttpClient { Timeout = timeout })
            using (var response = client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, deadline.Token).GetAwaiter().GetResult())
            {
                response.EnsureSuccessStatusCode();
                using var body = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
                using var output = File.Create(temporary);
                // The same deadline covers every read of the body, so a server that stalls after the
                // headers cannot hang the build while it holds the archive lock.
                body.CopyToAsync(output, 81920, deadline.Token).GetAwaiter().GetResult();
            }

            var actual = Sha256Of(temporary);
            if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.LogError(null, "WBRT020", null, null, 0, 0, 0, 0,
                    "Copilot runtime check: the archive downloaded from {0} has SHA-256 {1}, but build/copilot-runtime/archives.sha256 commits {2}. It was discarded (WB-024b).",
                    Url, actual, ExpectedSha256.ToLowerInvariant());
                return false;
            }

            File.Move(temporary, ArchivePath);
            return true;
        }
        catch (Exception exception) when (deadline.IsCancellationRequested && exception is OperationCanceledException or HttpRequestException or IOException)
        {
            Log.LogError(null, "WBRT022", null, null, 0, 0, 0, 0,
                "Copilot runtime check: could not fetch {0}: timed out after {1} s before the whole archive arrived (WB-024b).", Url, (int)timeout.TotalSeconds);
            return false;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            Log.LogError(null, "WBRT022", null, null, 0, 0, 0, 0,
                "Copilot runtime check: could not fetch {0}: {1} (WB-024b).", Url, exception.Message);
            return false;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static FileStream? AcquireLock(string path)
    {
        var deadline = DateTime.UtcNow.AddMinutes(15);
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(500);
            }
            catch (IOException)
            {
                return null;
            }
        }
    }

    internal static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return ToHex(sha.ComputeHash(stream));
    }

    internal static string ToHex(byte[] hash)
    {
        var builder = new StringBuilder(hash.Length * 2);
        foreach (var b in hash)
        {
            builder.Append(b.ToString("x2"));
        }

        return builder.ToString();
    }
}

/// <summary>
/// Requirements 1, 2 and 5: compares a set of runtime files with the committed per-RID manifest and
/// fails on any extra, missing or changed file. In "cache" mode the files are the ones the SDK is
/// about to copy (item metadata TargetPath); in "output" mode the task lists the runtime directory
/// itself, so a file nobody registered is still seen.
/// </summary>
public sealed class WorkbenchVerifyCopilotRuntime : Task
{
    private const string Sha256 = "sha256";
    private const string SortedLines = "sha256-sorted-lines";

    /// <summary>True on Windows, where '\' separates path parts; elsewhere it can be part of a file name.</summary>
    private static readonly bool BackslashIsSeparator = Path.DirectorySeparatorChar == '\\';

    [Required]
    public string Manifest { get; set; } = string.Empty;

    /// <summary>"cache" (before the SDK copies) or "output" (final contents).</summary>
    [Required]
    public string Mode { get; set; } = string.Empty;

    /// <summary>Where the files are, for messages.</summary>
    [Required]
    public string Location { get; set; } = string.Empty;

    /// <summary>Cache mode: the files the SDK will copy, with metadata TargetPath.</summary>
    public ITaskItem[] Files { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>Output mode: the runtimes/&lt;rid&gt;/native directory.</summary>
    public string OutputDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Output mode: the project's ReferenceCopyLocalPaths. Native assets of other packages that
    /// NuGet places in the same directory are allowed only if they match their package file.
    /// </summary>
    public ITaskItem[] OtherNativeAssets { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>Output mode: the directory prefix, runtimes/&lt;rid&gt;/native/.</summary>
    public string NativeSubDirectory { get; set; } = string.Empty;

    public override bool Execute()
    {
        if (!File.Exists(Manifest))
        {
            Log.LogError(null, "WBRT013", null, null, 0, 0, 0, 0,
                "Copilot runtime check: no committed manifest {0} for this runtime identifier, so the runtime in {1} cannot be verified (WB-024b).", Manifest, Location);
            return false;
        }

        if (!TryReadManifest(out var expected))
        {
            return false;
        }

        var cacheMode = string.Equals(Mode, "cache", StringComparison.Ordinal);
        var actual = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new List<string>();

        if (cacheMode)
        {
            // The SDK copies these in item order; a later source for the same path wins. Two different
            // source files for one target path are refused: whichever is checked, the other one could
            // be the one that reaches the output.
            foreach (var item in Files)
            {
                var target = Normalize(item.GetMetadata("TargetPath"));
                var source = item.GetMetadata("FullPath");
                if (File.Exists(source))
                {
                    if (actual.TryGetValue(target, out var earlier) && !string.Equals(earlier, source, StringComparison.Ordinal))
                    {
                        problems.Add($"duplicate: {target} (more than one source file)");
                    }

                    actual[target] = source;
                }
                else
                {
                    // A source that is not there (for example a skipped download) copies nothing.
                    actual.Remove(target);
                }
            }

            // The SDK writes .copilot-runtime-assets itself after copying; it is checked in the output.
            foreach (var generated in expected.Where(entry => entry.Value.Algorithm == SortedLines).Select(entry => entry.Key).ToList())
            {
                expected.Remove(generated);
            }
        }
        else
        {
            if (!Directory.Exists(OutputDirectory))
            {
                Log.LogError(null, "WBRT014", null, null, 0, 0, 0, 0,
                    "Copilot runtime check (output): {0} does not exist, so the build placed no runtime (ADR-0004 requirement 1, WB-024b).", Location);
                return false;
            }

            var root = Path.GetFullPath(OutputDirectory).TrimEnd('/', '\\') + Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                // Two files must never share a key: one would hide the other from every check below.
                var key = Normalize(Path.GetFullPath(file).Substring(root.Length));
                if (actual.ContainsKey(key))
                {
                    problems.Add($"duplicate: {key} (more than one file has this name)");
                    continue;
                }

                actual[key] = file;
            }

            var prefix = Normalize(NativeSubDirectory).TrimEnd('/') + "/";
            foreach (var asset in OtherNativeAssets)
            {
                var destination = Normalize(asset.GetMetadata("DestinationSubDirectory"));
                if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relative = destination.Substring(prefix.Length) + Path.GetFileName(asset.ItemSpec);
                if (expected.ContainsKey(relative))
                {
                    problems.Add($"conflict: {relative} (another package places a file the runtime manifest lists)");
                    continue;
                }

                if (!actual.TryGetValue(relative, out var placed))
                {
                    continue;
                }

                if (!string.Equals(WorkbenchFetchCopilotArchive.Sha256Of(placed), WorkbenchFetchCopilotArchive.Sha256Of(asset.GetMetadata("FullPath")), StringComparison.Ordinal))
                {
                    problems.Add($"changed: {relative} (differs from its package file)");
                }

                actual.Remove(relative);
            }
        }

        var missing = expected.Keys.Where(path => !actual.ContainsKey(path)).OrderBy(p => p, StringComparer.Ordinal).ToList();
        var extra = actual.Keys.Where(path => !expected.ContainsKey(path)).OrderBy(p => p, StringComparer.Ordinal).ToList();
        var changed = new List<string>();
        foreach (var path in expected.Keys.Where(actual.ContainsKey).OrderBy(p => p, StringComparer.Ordinal))
        {
            var entry = expected[path];
            var hash = entry.Algorithm == SortedLines ? SortedLinesHash(File.ReadAllText(actual[path])) : WorkbenchFetchCopilotArchive.Sha256Of(actual[path]);
            if (!string.Equals(hash, entry.Hash, StringComparison.OrdinalIgnoreCase))
            {
                changed.Add(path);
            }
        }

        problems.AddRange(changed.Select(path => "changed: " + path));
        problems.AddRange(missing.Select(path => "missing: " + path));
        problems.AddRange(extra.Select(path => "extra: " + path));

        if (problems.Count > 0)
        {
            const int Shown = 25;
            var shown = string.Join("; ", problems.Take(Shown)) + (problems.Count > Shown ? $"; and {problems.Count - Shown} more" : string.Empty);
            Log.LogError(null, cacheMode ? "WBRT010" : "WBRT011", null, null, 0, 0, 0, 0,
                "Copilot runtime check ({0}) failed for {1}: {2} file(s) do not match the committed manifest {3}: {4} (ADR-0004 requirement {5}, WB-024b).",
                cacheMode ? "before copy" : "output", Location, problems.Count, Manifest, shown, cacheMode ? "1 and 5" : "1 and 2");
            return false;
        }

        Log.LogMessage(MessageImportance.Normal, "Copilot runtime check ({0}): {1} file(s) in {2} match {3}.",
            cacheMode ? "before copy" : "output", expected.Count, Location, Manifest);
        return true;
    }

    /// <summary>
    /// A relative path with '/' separators. On Windows '\' is a separator too and becomes '/'. On
    /// macOS and Linux a backslash is an ordinary file-name character and is kept, so a file named
    /// <c>copilot-sdk\index.js</c> never takes the key of <c>copilot-sdk/index.js</c>.
    /// </summary>
    internal static string Normalize(string path)
    {
        var normalized = BackslashIsSeparator ? path.Replace('\\', '/') : path;
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized.Substring(2);
        }

        return normalized.TrimStart('/');
    }

    internal static string SortedLinesHash(string text)
    {
        var lines = text.Split('\n')
            .Select(line => line.TrimEnd('\r').Trim())
            .Where(line => line.Length > 0)
            .Select(line => BackslashIsSeparator ? line.Replace('\\', '/') : line)
            // The SDK appends to the same item lists in two targets, so a project that runs both
            // writes every name twice. The file is compared as a set of names.
            .Distinct(StringComparer.Ordinal)
            .OrderBy(line => line, StringComparer.Ordinal);
        using var sha = SHA256.Create();
        return WorkbenchFetchCopilotArchive.ToHex(sha.ComputeHash(new UTF8Encoding(false).GetBytes(string.Join("\n", lines))));
    }

    private bool TryReadManifest(out Dictionary<string, (string Algorithm, string Hash)> entries)
    {
        entries = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        var lineNumber = 0;
        foreach (var raw in File.ReadAllLines(Manifest))
        {
            lineNumber++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Split(new[] { ' ' }, 3, StringSplitOptions.None);
            if (parts.Length != 3 || (parts[0] != Sha256 && parts[0] != SortedLines) || parts[1].Length != 64 || parts[2].Length == 0
                || entries.ContainsKey(parts[2]))
            {
                Log.LogError(null, "WBRT015", Manifest, null, lineNumber, 0, 0, 0,
                    "Copilot runtime check: malformed or duplicate manifest line {0} in {1} (WB-024b).", lineNumber, Manifest);
                return false;
            }

            entries[parts[2]] = (parts[0], parts[1]);
        }

        if (entries.Count == 0)
        {
            Log.LogError(null, "WBRT015", null, null, 0, 0, 0, 0, "Copilot runtime check: manifest {0} lists no files (WB-024b).", Manifest);
            return false;
        }

        return true;
    }
}

/// <summary>
/// Maintenance only, run by hand through the WorkbenchWriteCopilotRuntimeManifest target: writes the
/// manifest for the files the SDK would copy from a cache that was filled from the verified archive.
/// </summary>
public sealed class WorkbenchWriteCopilotRuntimeManifest : Task
{
    [Required]
    public string Manifest { get; set; } = string.Empty;

    [Required]
    public ITaskItem[] Files { get; set; } = Array.Empty<ITaskItem>();

    /// <summary>The names the SDK writes into .copilot-runtime-assets.</summary>
    public string[] AssetListEntries { get; set; } = Array.Empty<string>();

    [Required]
    public string Header { get; set; } = string.Empty;

    public override bool Execute()
    {
        var entries = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in Files)
        {
            var target = WorkbenchVerifyCopilotRuntime.Normalize(item.GetMetadata("TargetPath"));
            var source = item.GetMetadata("FullPath");
            if (sources.TryGetValue(target, out var earlier) && !string.Equals(earlier, source, StringComparison.Ordinal))
            {
                Log.LogError(null, "WBRT015", null, null, 0, 0, 0, 0,
                    "Copilot runtime check: two source files have the target path {0}; no manifest was written (WB-024b).", target);
                return false;
            }

            sources[target] = source;
            entries[target] = "sha256 " + WorkbenchFetchCopilotArchive.Sha256Of(source);
        }

        if (AssetListEntries.Length > 0)
        {
            entries[".copilot-runtime-assets"] = "sha256-sorted-lines " + WorkbenchVerifyCopilotRuntime.SortedLinesHash(string.Join("\n", AssetListEntries));
        }

        var builder = new StringBuilder();
        foreach (var line in Header.Split('|'))
        {
            builder.Append("# ").Append(line.Trim()).Append('\n');
        }

        foreach (var entry in entries)
        {
            builder.Append(entry.Value).Append(' ').Append(entry.Key).Append('\n');
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Manifest)!);
        File.WriteAllText(Manifest, builder.ToString(), new UTF8Encoding(false));
        Log.LogMessage(MessageImportance.High, "Wrote {0} ({1} files).", Manifest, entries.Count);
        return true;
    }
}

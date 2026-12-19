using System.Collections;
using Workbench.Core.Diagnostics;

namespace Workbench.Core.Processes;

/// <summary>
/// The environment every child process in <see cref="Processes"/> gets (WB-049, SEC-12): a copy of
/// the parent's, minus token-like variables and GitHub and Copilot variables, with <c>PATH</c>
/// rebuilt from absolute entries only.
/// </summary>
/// <remarks>
/// <para>
/// Names are judged by <see cref="SecretNames.IsSecretName"/>, the same rule the log redactor uses,
/// so there is one list of token-like names. <c>GH_*</c>, <c>GITHUB_*</c> and <c>COPILOT_*</c> are
/// dropped whatever their suffix.
/// </para>
/// <para>
/// <c>PATH</c> matters even though the child is started from an absolute path: npm's <c>squad</c>
/// is a <c>#!/usr/bin/env node</c> script, and <c>env</c> looks <c>node</c> up on the child's
/// <c>PATH</c>. An empty, <c>.</c> or relative entry would let a <c>node</c> planted in the project
/// run. When no absolute entry is left, macOS and Linux get <c>/usr/bin:/bin</c>: an empty or
/// missing <c>PATH</c> can mean the current directory to <c>execvp</c>. On Windows the variable is
/// left out instead, because <c>CreateProcess</c> with an absolute path does not search it.
/// </para>
/// </remarks>
internal static class ChildEnvironment
{
    /// <summary>The <c>PATH</c> used on macOS and Linux when the parent's has no absolute entry.</summary>
    internal const string UnixFallbackPath = "/usr/bin:/bin";

    private static readonly string[] DroppedPrefixes = ["GH_", "GITHUB_", "COPILOT_"];

    /// <summary>Reduces <paramref name="environment"/> for this operating system.</summary>
    public static Dictionary<string, string> Reduce(IDictionary environment) =>
        Reduce(environment, OperatingSystem.IsWindows());

    /// <summary>Reduces <paramref name="environment"/> as on Windows or as on macOS and Linux.</summary>
    internal static Dictionary<string, string> Reduce(IDictionary environment, bool windows)
    {
        ArgumentNullException.ThrowIfNull(environment);

        // Windows variable names are case-insensitive; elsewhere PATH and Path are different variables.
        var names = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var separator = windows ? ';' : ':';
        var reduced = new Dictionary<string, string>(names);

        foreach (DictionaryEntry entry in environment)
        {
            if (entry.Key is not string name || name.Length == 0 || IsDropped(name))
            {
                continue;
            }

            var value = entry.Value as string ?? string.Empty;
            if (names.Equals(name, "PATH"))
            {
                var path = AbsoluteEntries(value, separator);
                if (path.Length == 0)
                {
                    if (windows)
                    {
                        continue;
                    }

                    path = UnixFallbackPath;
                }

                value = path;
            }

            reduced[name] = value;
        }

        if (!windows && !reduced.ContainsKey("PATH"))
        {
            reduced["PATH"] = UnixFallbackPath;
        }

        return reduced;
    }

    /// <summary>True for a name the child must not see.</summary>
    internal static bool IsDropped(string name) =>
        SecretNames.IsSecretName(name)
        || DroppedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The fully qualified entries of a <c>PATH</c> value, in order, joined again.</summary>
    internal static string AbsoluteEntries(string path, char separator) =>
        string.Join(separator, path.Split(separator).Where(IsAbsoluteEntry));

    /// <summary>
    /// True for a <c>PATH</c> entry that names a directory without reference to the working
    /// directory. Empty, <c>.</c>, relative, drive-relative (<c>C:bin</c>) and rooted-but-not-qualified
    /// (<c>\bin</c> on Windows) entries are all false.
    /// </summary>
    internal static bool IsAbsoluteEntry(string entry) =>
        entry.Length > 0 && entry.Trim() == entry && Path.IsPathFullyQualified(entry);
}

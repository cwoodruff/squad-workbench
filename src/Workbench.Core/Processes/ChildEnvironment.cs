using System.Collections;
using Workbench.Core.Diagnostics;

namespace Workbench.Core.Processes;

/// <summary>
/// The environment every child process in <see cref="Processes"/> gets (WB-049, SEC-12): a copy of
/// the parent's, minus token-like variables, GitHub and Copilot variables and loader variables,
/// with <c>PATH</c> rebuilt from absolute entries only.
/// </summary>
/// <remarks>
/// <para>
/// Names are judged by <see cref="SecretNames.IsSecretName"/>, the same rule the log redactor uses,
/// so there is one list of token-like names. <c>GH_*</c>, <c>GITHUB_*</c> and <c>COPILOT_*</c> are
/// dropped whatever their suffix.
/// </para>
/// <para>
/// Loader variables are dropped because their values can be relative, and the child runs with the
/// project as its working directory. npm's <c>squad</c> runs under <c>node</c>, which resolves
/// <c>NODE_OPTIONS=--require ./x.js</c> (and <c>--import</c>) against the working directory, so a
/// relative reference in the user's own environment would run a file planted in the project. The
/// same holds for <c>NODE_PATH</c>, <c>NODE_EXTRA_CA_CERTS</c> (a planted CA), <c>LD_PRELOAD</c>
/// and <c>DYLD_*</c>. <see cref="LoaderNames"/> mirrors <c>NODE_OPTIONS</c> from ADR-0004's
/// <c>LaunchGuard.RefusedEnvironmentNames</c> rather than reading that list: the launch guard
/// belongs to the Copilot runtime and its list may change for Copilot's reasons. A test pins that
/// every name the launch guard refuses is also dropped here.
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

    /// <summary>Loader variables whose relative values would resolve against the project (ADR-0004, design review risk 1).</summary>
    internal static readonly string[] LoaderNames = ["NODE_OPTIONS", "NODE_PATH", "NODE_EXTRA_CA_CERTS", "LD_PRELOAD"];

    /// <summary>Loader variable prefixes: the macOS dynamic loader reads every <c>DYLD_*</c> name.</summary>
    internal static readonly string[] LoaderPrefixes = ["DYLD_"];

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
                var path = AbsoluteEntries(value, separator, windows);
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
        || DroppedPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        || IsLoaderVariable(name);

    /// <summary>
    /// True for a loader variable. Names compare ignoring case on every system, like the prefixes
    /// above and the launch guard: Windows names are case-insensitive, and dropping a lowercase
    /// variant on macOS and Linux costs nothing.
    /// </summary>
    internal static bool IsLoaderVariable(string name) =>
        LoaderNames.Contains(name, StringComparer.OrdinalIgnoreCase)
        || LoaderPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>The fully qualified entries of a <c>PATH</c> value, in order, joined again.</summary>
    internal static string AbsoluteEntries(string path, char separator, bool windows) =>
        string.Join(separator, path.Split(separator).Where(entry => IsAbsoluteEntry(entry, windows)));

    /// <summary>
    /// True for a <c>PATH</c> entry that names a directory without reference to the working
    /// directory, by this operating system's rules.
    /// </summary>
    internal static bool IsAbsoluteEntry(string entry) => IsAbsoluteEntry(entry, OperatingSystem.IsWindows());

    /// <summary>
    /// True for a <c>PATH</c> entry that names a directory without reference to the working
    /// directory, by Windows rules or by macOS and Linux rules whatever system runs the code, so the
    /// <c>windows</c> flag of <see cref="Reduce(IDictionary, bool)"/> decides the whole reduction.
    /// Empty, <c>.</c>, relative, padded, drive-relative (<c>C:bin</c>) and rooted-but-not-qualified
    /// (<c>\bin</c> on Windows) entries are all false. On each system the rule is the one
    /// <see cref="Path.IsPathFullyQualified(string)"/> applies there.
    /// </summary>
    internal static bool IsAbsoluteEntry(string entry, bool windows) =>
        entry.Length > 0 && entry.Trim() == entry && (windows ? IsFullyQualifiedOnWindows(entry) : entry[0] == '/');

    // Mirrors .NET's Windows PathInternal.IsPartiallyQualified, negated: a UNC or device path
    // (two separators, or a separator and '?'), or a drive letter, a colon and a separator.
    private static bool IsFullyQualifiedOnWindows(string path)
    {
        static bool IsSeparator(char c) => c is '\\' or '/';

        if (path.Length < 2)
        {
            return false;
        }

        if (IsSeparator(path[0]))
        {
            return path[1] == '?' || IsSeparator(path[1]);
        }

        return path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && IsSeparator(path[2]);
    }
}

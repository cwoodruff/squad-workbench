using System.Text;
using Microsoft.Win32.SafeHandles;
using Workbench.Core.IO;

namespace Workbench.Core.SquadContext;

/// <summary>
/// Where a folder sits in git (WB-059, FR-20): the repository, the worktree, the branch and the
/// remote, read from the git directory's files. Every string is display text that came from the
/// repository and is untrusted (SEC-10): show it through the SEC-10 escaper.
/// </summary>
/// <param name="WorktreeRoot">The folder that holds the <c>.git</c> directory or file: the top of the checkout the folder is in.</param>
/// <param name="RepositoryRoot">
/// The repository's main checkout. The same as <paramref name="WorktreeRoot"/> for a normal clone;
/// for a linked worktree, the folder of the repository it was added from.
/// </param>
/// <param name="IsLinkedWorktree">True when the checkout is a worktree added with <c>git worktree add</c>.</param>
/// <param name="Branch">The branch checked out, or null when HEAD is detached or could not be read.</param>
/// <param name="DetachedAt">The abbreviated commit when HEAD is detached; null otherwise.</param>
/// <param name="RemoteName">The remote shown: the branch's own remote, else <c>origin</c>, else the first one. Null when there is none.</param>
/// <param name="RemoteUrl">That remote's URL with any user name, password or token, query and fragment removed. Null when there is none.</param>
/// <param name="Problem">Why part of the context is missing (for example HEAD could not be read), or null.</param>
public sealed record GitContext(
    string WorktreeRoot,
    string RepositoryRoot,
    bool IsLinkedWorktree,
    string? Branch,
    string? DetachedAt,
    string? RemoteName,
    string? RemoteUrl,
    string? Problem);

/// <summary>Reads a folder's <see cref="GitContext"/> without running git (WB-059).</summary>
public interface IGitContextReader
{
    /// <summary>
    /// Reads the git context of <paramref name="workingDirectory"/>, an absolute path. Returns null
    /// when the folder is not in a repository. Never throws for repository content; a git
    /// directory that cannot be read gives a context with <see cref="GitContext.Problem"/> set.
    /// </summary>
    /// <exception cref="ArgumentException">The path is not fully qualified.</exception>
    public GitContext? Read(string workingDirectory);
}

/// <summary>
/// The <see cref="IGitContextReader"/>. It never runs git or any other process, so nothing a
/// repository's configuration names (<c>core.fsmonitor</c>, hooks, <c>core.sshCommand</c>,
/// credential helpers, filters) can run (M3 design review, risk 11).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>The walk is the project detector's: the nearest ancestor, or the folder itself,
/// holding a <c>.git</c> directory or file; the user's home directory is never matched as an
/// ancestor and the walk never goes above it.</description></item>
/// <item><description>Exactly four files are read: the <c>.git</c> file (its <c>gitdir:</c> line),
/// <c>commondir</c>, <c>HEAD</c> and <c>config</c>. Each is read through <see cref="RegularFile"/>
/// (no link, no FIFO, socket or device, no blocking open) and capped at <see cref="MaxFileBytes"/>;
/// a larger file is not used. No ref, pack, index or object file is read, and <c>include</c> and
/// <c>includeIf</c> in the config are not followed.</description></item>
/// <item><description>The <c>gitdir:</c> pointer and <c>commondir</c> are repository-controlled. They
/// only choose which folder the fixed file names are read from; what is read there is parsed
/// strictly (a HEAD that is neither a ref nor a commit id makes the folder "not a repository"), and
/// only a branch name and a remote URL ever leave this class.</description></item>
/// <item><description>The remote URL loses its user information (<c>https://user:token@host</c> is
/// shown as <c>https://host</c>, <c>git@host:path</c> as <c>host:path</c>), its query and its
/// fragment before it is returned.</description></item>
/// </list>
/// </remarks>
internal sealed class GitContextReader : IGitContextReader
{
    /// <summary>The most bytes read from any one git file.</summary>
    public const int MaxFileBytes = 64 * 1024;

    /// <summary>The longest branch or remote name returned; a longer one is cut with an ellipsis.</summary>
    internal const int MaxNameLength = 256;

    /// <summary>The longest remote URL returned; a longer one is cut with an ellipsis.</summary>
    internal const int MaxUrlLength = 2048;

    private const string GitMarker = ".git";
    private const string HeadRefPrefix = "ref:";
    private const string BranchRefPrefix = "refs/heads/";
    private const int ShortCommitLength = 12;

    private readonly string? _homeDirectory;

    /// <summary>Creates a reader whose walk stops at the current user's home directory.</summary>
    public GitContextReader()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
    {
    }

    /// <summary>Creates a reader whose walk stops at <paramref name="homeDirectory"/>. For tests.</summary>
    internal GitContextReader(string? homeDirectory)
    {
        _homeDirectory = string.IsNullOrEmpty(homeDirectory)
            || !Path.IsPathFullyQualified(homeDirectory)
            || !Directory.Exists(homeDirectory)
                ? null
                : RealPath.Resolve(homeDirectory);
    }

    /// <inheritdoc />
    public GitContext? Read(string workingDirectory)
    {
        ArgumentException.ThrowIfNullOrEmpty(workingDirectory);
        if (!Path.IsPathFullyQualified(workingDirectory))
        {
            throw new ArgumentException("The working directory must be fully qualified.", nameof(workingDirectory));
        }

        if (!Directory.Exists(workingDirectory))
        {
            return null;
        }

        string folder;
        try
        {
            folder = RealPath.Resolve(workingDirectory);
        }
        catch (IOException)
        {
            return null;
        }

        var worktreeRoot = FindWorktreeRoot(folder);
        if (worktreeRoot is null)
        {
            return null;
        }

        try
        {
            return ReadAt(worktreeRoot);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Unreadable(worktreeRoot, "The repository's git folder could not be read.");
        }
    }

    /// <summary>
    /// The URL with the user information, query and fragment removed, and cut to
    /// <see cref="MaxUrlLength"/>. A local path is returned as it is.
    /// </summary>
    internal static string SanitizeRemoteUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var value = url.Trim();

        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        string result;
        if (scheme > 0 && IsScheme(value.AsSpan(0, scheme)))
        {
            var rest = value[(scheme + 3)..];
            var end = rest.IndexOfAny(['/', '?', '#']);
            var authority = end < 0 ? rest : rest[..end];
            var path = end < 0 ? "" : rest[end..];
            var at = authority.LastIndexOf('@');
            if (at >= 0)
            {
                authority = authority[(at + 1)..];
            }

            var cut = path.IndexOfAny(['?', '#']);
            if (cut >= 0)
            {
                path = path[..cut];
            }

            result = string.Concat(value.AsSpan(0, scheme + 3), authority, path);
        }
        else
        {
            // scp-like "user@host:path", or a local path. User information can only come before
            // the first '/', so a local path such as /srv/a@b/repo is left alone.
            var slash = value.IndexOfAny(['/', '\\']);
            var head = slash < 0 ? value : value[..slash];
            var at = head.LastIndexOf('@');
            result = at >= 0 ? value[(at + 1)..] : value;
        }

        return Cut(result, MaxUrlLength);
    }

    /// <summary>Parses HEAD's content: the branch, or the detached commit. False when it is neither.</summary>
    internal static bool TryParseHead(string text, out string? branch, out string? detachedAt)
    {
        branch = null;
        detachedAt = null;
        var line = FirstLine(text);
        if (line.StartsWith(HeadRefPrefix, StringComparison.Ordinal))
        {
            var target = line[HeadRefPrefix.Length..].Trim();
            if (target.Length == 0 || target.Any(char.IsControl))
            {
                return false;
            }

            branch = Cut(target.StartsWith(BranchRefPrefix, StringComparison.Ordinal) ? target[BranchRefPrefix.Length..] : target, MaxNameLength);
            return branch.Length > 0;
        }

        if (line.Length is 40 or 64 && line.All(char.IsAsciiHexDigit))
        {
            detachedAt = line[..ShortCommitLength].ToLowerInvariant();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Finds the remote to show in a git config: the <paramref name="branch"/>'s <c>remote</c>, else
    /// <c>origin</c>, else the first remote with a URL. Includes are not followed.
    /// </summary>
    internal static (string Name, string Url)? FindRemote(string config, string? branch)
    {
        ArgumentNullException.ThrowIfNull(config);
        var urls = new List<(string Name, string Url)>();
        string? branchRemote = null;
        string? section = null;
        string? subsection = null;

        foreach (var rawLine in config.Split('\n'))
        {
            var line = StripComment(rawLine).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line[0] == '[')
            {
                (section, subsection) = ParseSection(line);
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals <= 0)
            {
                continue;
            }

            var key = line[..equals].Trim();
            var value = Unquote(line[(equals + 1)..].Trim());
            if (section == "remote" && subsection is not null && key.Equals("url", StringComparison.OrdinalIgnoreCase))
            {
                if (!urls.Exists(entry => entry.Name == subsection))
                {
                    urls.Add((subsection, value));
                }
            }
            else if (section == "branch" && branch is not null && subsection == branch && key.Equals("remote", StringComparison.OrdinalIgnoreCase))
            {
                branchRemote = value;
            }
        }

        foreach (var wanted in new[] { branchRemote, "origin" })
        {
            if (wanted is not null && urls.FindIndex(entry => entry.Name == wanted) is var index and >= 0)
            {
                return urls[index];
            }
        }

        return urls.Count > 0 ? urls[0] : null;
    }

    private string? FindWorktreeRoot(string folder)
    {
        for (var directory = folder; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (_homeDirectory is not null && !RealPath.AreSame(directory, folder) && RealPath.AreSame(directory, _homeDirectory))
            {
                return null;
            }

            var git = Path.Combine(directory, GitMarker);
            if (Directory.Exists(git) || File.Exists(git) || new FileInfo(git).LinkTarget is not null)
            {
                return directory;
            }
        }

        return null;
    }

    private static GitContext? ReadAt(string worktreeRoot)
    {
        var marker = Path.Combine(worktreeRoot, GitMarker);
        string gitDirectory;
        if (Directory.Exists(marker) && new DirectoryInfo(marker).LinkTarget is null)
        {
            gitDirectory = marker;
        }
        else if (File.Exists(marker))
        {
            var content = ReadSmallFile(marker);
            if (content is null)
            {
                return Unreadable(worktreeRoot, "The .git file could not be read.");
            }

            var line = FirstLine(content);
            if (!line.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                return Unreadable(worktreeRoot, "The .git file does not name a git folder.");
            }

            var target = line["gitdir:".Length..].Trim();
            if (target.Length == 0 || target.Any(char.IsControl))
            {
                return Unreadable(worktreeRoot, "The .git file does not name a git folder.");
            }

            gitDirectory = Path.GetFullPath(target, worktreeRoot);
            if (!Directory.Exists(gitDirectory))
            {
                return Unreadable(worktreeRoot, "The git folder the .git file names does not exist.");
            }
        }
        else
        {
            return Unreadable(worktreeRoot, "The .git entry is a link, so it was not followed.");
        }

        var head = ReadSmallFile(Path.Combine(gitDirectory, "HEAD"));
        if (head is null || !TryParseHead(head, out var branch, out var detachedAt))
        {
            // Without a valid HEAD, git itself does not treat the folder as a repository.
            return null;
        }

        var commonDirectory = gitDirectory;
        var commondir = ReadSmallFile(Path.Combine(gitDirectory, "commondir"));
        if (commondir is not null)
        {
            var target = FirstLine(commondir);
            if (target.Length > 0 && !target.Any(char.IsControl))
            {
                var resolved = Path.GetFullPath(target, gitDirectory);
                if (Directory.Exists(resolved))
                {
                    commonDirectory = resolved;
                }
            }
        }

        var isLinkedWorktree = !string.Equals(
            Path.TrimEndingDirectorySeparator(commonDirectory),
            Path.TrimEndingDirectorySeparator(gitDirectory),
            RealPath.Comparison);
        var repositoryRoot = isLinkedWorktree && IsNamedGit(commonDirectory)
            ? Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(commonDirectory)) ?? worktreeRoot
            : worktreeRoot;

        string? remoteName = null;
        string? remoteUrl = null;
        var config = ReadSmallFile(Path.Combine(commonDirectory, "config"));
        if (config is not null && FindRemote(config, branch) is { } remote)
        {
            remoteName = Cut(remote.Name.Trim(), MaxNameLength);
            remoteUrl = SanitizeRemoteUrl(remote.Url);
        }

        return new GitContext(worktreeRoot, repositoryRoot, isLinkedWorktree, branch, detachedAt, remoteName, remoteUrl, null);
    }

    private static GitContext Unreadable(string worktreeRoot, string problem) =>
        new(worktreeRoot, worktreeRoot, false, null, null, null, null, problem);

    private static bool IsNamedGit(string directory) =>
        string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), GitMarker, RealPath.Comparison);

    /// <summary>Reads a regular file of at most <see cref="MaxFileBytes"/>; null when absent, not regular, too large or unreadable.</summary>
    private static string? ReadSmallFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (OperatingSystem.IsWindows() && (info.LinkTarget is not null || !info.Exists))
            {
                return null;
            }

            using SafeFileHandle? handle = RegularFile.OpenForRead(path, OperatingSystem.IsWindows() ? info.Attributes : default, FileShare.ReadWrite | FileShare.Delete);
            if (handle is null)
            {
                return null;
            }

            var buffer = new byte[MaxFileBytes + 1];
            var total = 0;
            while (total < buffer.Length)
            {
                var read = RandomAccess.Read(handle, buffer.AsSpan(total), total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            return total > MaxFileBytes ? null : new UTF8Encoding(false, false).GetString(buffer, 0, total);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FirstLine(string text)
    {
        var span = text.AsSpan();
        if (span.Length > 0 && span[0] == '\uFEFF')
        {
            span = span[1..];
        }

        var end = span.IndexOfAny('\r', '\n');
        return (end < 0 ? span : span[..end]).Trim().ToString();
    }

    private static (string? Section, string? Subsection) ParseSection(string line)
    {
        var close = line.LastIndexOf(']');
        if (close < 0)
        {
            return (null, null);
        }

        var inner = line[1..close].Trim();
        var quote = inner.IndexOf('"');
        if (quote < 0)
        {
            // [section] or the old [section.subsection] form.
            var dot = inner.IndexOf('.');
            return dot < 0
                ? (inner.ToLowerInvariant(), null)
                : (inner[..dot].Trim().ToLowerInvariant(), inner[(dot + 1)..].Trim());
        }

        var name = inner[..quote].Trim().ToLowerInvariant();
        var end = inner.LastIndexOf('"');
        var subsection = end > quote ? inner[(quote + 1)..end].Replace("\\\"", "\"", StringComparison.Ordinal).Replace("\\\\", "\\", StringComparison.Ordinal) : null;
        return (name, subsection);
    }

    private static string StripComment(string line)
    {
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\')
            {
                i++;
            }
            else if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && (c == '#' || c == ';'))
            {
                return line[..i];
            }
        }

        return line;
    }

    private static string Unquote(string value)
    {
        var builder = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '"')
            {
                continue;
            }

            if (c == '\\' && i + 1 < value.Length)
            {
                i++;
                builder.Append(value[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'b' => '\b',
                    _ => value[i],
                });
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString().Trim();
    }

    private static bool IsScheme(ReadOnlySpan<char> scheme)
    {
        if (!char.IsAsciiLetter(scheme[0]))
        {
            return false;
        }

        foreach (var c in scheme)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('+' or '-' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Cuts to at most <paramref name="max"/> characters with an ellipsis, never between a surrogate pair.</summary>
    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var keep = max - 1;
        if (char.IsHighSurrogate(text[keep - 1]))
        {
            keep--;
        }

        return string.Concat(text.AsSpan(0, keep), "…");
    }
}

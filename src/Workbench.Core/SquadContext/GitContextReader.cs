using System.Net;
using System.Net.Sockets;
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
/// fragment before it is returned, after any remote-helper prefix (<c>gcrypt::https://...</c>). A
/// URL that cannot be read with confidence is shown hidden, never as written.</description></item>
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

    /// <summary>Shown in place of a remote URL, or the part of one, that cannot be read with confidence.</summary>
    internal const string HiddenUrl = "(hidden)";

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
    /// <remarks>
    /// Fails closed: a URL that cannot be read with confidence is shown as <see cref="HiddenUrl"/>
    /// (after its scheme or transport, when those parse), never as it was written. That covers a
    /// control character anywhere, an authority that is not a host and optional port once the user
    /// information is gone (a port must be digits after a ':'), an scp-like host that is empty or
    /// not a host name, a remote-helper address that contains white space (for example
    /// <c>ext::</c>, whose address is a command line), and any address that contains a '[' and is
    /// not one of the two bracketed IPv6 shapes <see cref="SanitizeBracketedAddress"/> allows.
    /// </remarks>
    internal static string SanitizeRemoteUrl(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var value = url.Trim();
        if (value.Any(char.IsControl))
        {
            return HiddenUrl;
        }

        // Git's remote-helper form, "<transport>::<address>" (git-remote-gcrypt,
        // persistent-https::, codecommit::, hg:: ...). Git checks for it before "://", and the
        // address may itself be in that form, so every prefix is kept and the address that
        // remains is sanitized like any other URL. A loop, not recursion: the config can hold
        // thousands of prefixes.
        var helpers = 0;
        while (HelperPrefixLength(value.AsSpan(helpers)) is var length and > 0)
        {
            helpers += length + 2;
        }

        var address = value[helpers..];
        var result = helpers > 0 && address.Any(char.IsWhiteSpace)
            ? HiddenUrl
            : address.Contains('[') ? SanitizeBracketedAddress(address) : SanitizeAddress(address);
        return Cut(string.Concat(value.AsSpan(0, helpers), result), MaxUrlLength);
    }

    /// <summary>Sanitizes a URL, scp-like address or local path that has no remote-helper prefix and no '['.</summary>
    private static string SanitizeAddress(string value)
    {
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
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

            if (!IsHostAndPort(authority))
            {
                // What is left is not a host, so part of the user information may still be in it
                // (https://user:pa/SECRET@host, https://user:SECRET@host\path).
                return string.Concat(value.AsSpan(0, scheme + 3), HiddenUrl);
            }

            var cut = path.IndexOfAny(['?', '#']);
            if (cut >= 0)
            {
                path = path[..cut];
            }

            return string.Concat(value.AsSpan(0, scheme + 3), authority, path);
        }

        // scp-like "user@host:path", or a local path. User information can only come before
        // the first '/', so a local path such as /srv/a@b/repo is left alone.
        var slash = value.IndexOfAny(['/', '\\']);
        var head = slash < 0 ? value : value[..slash];
        var userEnd = head.LastIndexOf('@');
        var remainder = userEnd >= 0 ? value[(userEnd + 1)..] : value;

        var hostEnd = ScpHostLength(remainder);
        if (hostEnd < 0 || (userEnd < 0 && hostEnd == 1 && char.IsAsciiLetter(remainder[0])))
        {
            // No host part: a local path (a drive letter such as C:\repo included).
            return remainder;
        }

        return IsHost(remainder.AsSpan(0, hostEnd)) ? remainder : HiddenUrl;
    }

    /// <summary>
    /// Sanitizes an address (no remote-helper prefix) that contains a '[', by allow-list rather
    /// than by parsing: it is shown only when the whole address is one of these two shapes, and
    /// hidden otherwise (after its scheme, for a URL).
    /// <list type="bullet">
    /// <item><description>URL: <c>scheme://[user@][IPv6(%zone)][:port]/path</c>, shown without
    /// the user, query and fragment.</description></item>
    /// <item><description>scp-like: <c>[user@][IPv6(%zone)]:path</c>, shown without the user.</description></item>
    /// </list>
    /// In both, the address holds exactly one '[' and one ']', the brackets hold an IPv6 address
    /// with an optional zone of unreserved characters (<see cref="IsIpv6Literal"/>), the user part
    /// is empty or ends in its only '@' and has no ':', '[', ']', '/', '\', '?', '#' or white
    /// space, a port is one or more digits, and nothing else may come between the ']' and the path.
    /// A local path that contains a '[' (<c>[draft]/r.git</c>) is shown as written only when it
    /// has no ':' and no '@'.
    /// </summary>
    /// <remarks>
    /// Git finds a bracketed host in more places than this (after the first <c>@[</c>, else at the
    /// start; an '@' or ':' inside the brackets is part of the host), and five revisions of a parser
    /// that tried to match it each let user information through somewhere. An allow-list fails
    /// closed instead: an odd but harmless remote may be hidden, but no shape that was not listed
    /// is ever shown.
    /// </remarks>
    private static string SanitizeBracketedAddress(string value)
    {
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        var isUrl = scheme > 0 && IsScheme(value.AsSpan(0, scheme));
        var start = isUrl ? scheme + 3 : 0;
        var open = value.IndexOf('[');
        var close = value.IndexOf(']');
        var allowed = open >= start
            && close > open
            && value.IndexOf('[', open + 1) < 0
            && value.IndexOf(']', close + 1) < 0
            && IsUserPart(value.AsSpan(start, open - start))
            && IsIpv6Literal(value.AsSpan(open + 1, close - open - 1));

        if (isUrl)
        {
            var port = allowed ? PortLength(value.AsSpan(close + 1)) : -1;
            var pathStart = close + 1 + port;
            if (port < 0 || pathStart >= value.Length || value[pathStart] != '/')
            {
                return string.Concat(value.AsSpan(0, start), HiddenUrl);
            }

            // The host and port as written, then the path without its query and fragment.
            var path = value.AsSpan(pathStart);
            var cut = path.IndexOfAny('?', '#');
            return string.Concat(value.AsSpan(0, start), value.AsSpan(open, pathStart - open), cut < 0 ? path : path[..cut]);
        }

        if (allowed && close + 1 < value.Length && value[close + 1] == ':')
        {
            return value[open..];
        }

        // Not an allowed shape. Without a ':' or an '@' it can hold neither a host nor user
        // information, so it is a local path; anything else is hidden.
        return value.Contains(':') || value.Contains('@') ? HiddenUrl : value;
    }

    /// <summary>
    /// True when <paramref name="text"/>, everything between the scheme (or the start) and the '[',
    /// is empty or a user name followed by its only '@', with none of the characters that could
    /// hide a password, a second host or a path in it.
    /// </summary>
    private static bool IsUserPart(ReadOnlySpan<char> text)
    {
        if (text.Length == 0)
        {
            return true;
        }

        if (text[^1] != '@')
        {
            return false;
        }

        var user = text[..^1];
        if (user.Contains('@'))
        {
            return false;
        }

        foreach (var c in user)
        {
            if (char.IsWhiteSpace(c) || c is ':' or '/' or '\\' or '?' or '#')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The length of the <c>:port</c> after a URL's bracketed host (0 when there is none), or -1
    /// when what follows the ']' starts with a ':' that is not followed by one or more digits.
    /// </summary>
    private static int PortLength(ReadOnlySpan<char> afterHost)
    {
        if (afterHost.Length == 0 || afterHost[0] != ':')
        {
            return 0;
        }

        var digits = afterHost[1..].IndexOfAnyExceptInRange('0', '9');
        var length = digits < 0 ? afterHost.Length - 1 : digits;
        return length > 0 ? length + 1 : -1;
    }

    /// <summary>
    /// The length of a <c>&lt;transport&gt;</c> before <c>::</c> at the start of
    /// <paramref name="value"/>, using git's rule (a letter, then letters, digits, '+', '-' or
    /// '.'); 0 when there is none.
    /// </summary>
    private static int HelperPrefixLength(ReadOnlySpan<char> value)
    {
        var separator = value.IndexOf("::", StringComparison.Ordinal);
        return separator > 0 && IsScheme(value[..separator]) ? separator : 0;
    }

    /// <summary>
    /// Where the host of an scp-like address ends (the ':' after it), or -1 when the address has
    /// no ':' before its first '/' and is a local path.
    /// </summary>
    private static int ScpHostLength(string value)
    {
        var slash = value.IndexOfAny(['/', '\\']);
        var head = slash < 0 ? value.AsSpan() : value.AsSpan(0, slash);
        return head.IndexOf(':');
    }

    /// <summary>
    /// True when <paramref name="authority"/> is empty (<c>file:///</c>) or a host with an
    /// optional numeric port.
    /// </summary>
    private static bool IsHostAndPort(string authority)
    {
        if (authority.Length == 0)
        {
            return true;
        }

        var hostEnd = authority.IndexOf(':');
        var host = hostEnd < 0 ? authority : authority[..hostEnd];
        var port = hostEnd < 0 ? "" : authority[(hostEnd + 1)..];
        return IsHost(host) && port.AsSpan().IndexOfAnyExceptInRange('0', '9') < 0;
    }

    /// <summary>
    /// True when <paramref name="host"/> is a registered name made of RFC 3986 unreserved
    /// characters, percent escapes and sub-delimiters. A bracketed host never reaches here: an
    /// address with a '[' goes to <see cref="SanitizeBracketedAddress"/>.
    /// </summary>
    private static bool IsHost(ReadOnlySpan<char> host)
    {
        foreach (var c in host)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or '_' or '~' or '%' or '!' or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '='))
            {
                return false;
            }
        }

        return host.Length > 0;
    }

    /// <summary>
    /// True when <paramref name="literal"/>, the text between the brackets, is an IPv6 address with
    /// an optional zone (RFC 6874: <c>fe80::1%25en0</c>) made of unreserved characters and percent
    /// escapes. Anything else in brackets (<c>[user:pa]</c>) may be user information, so it is not
    /// a host. The zone is checked here, not by <see cref="IPAddress.TryParse(ReadOnlySpan{char}, out IPAddress?)"/>,
    /// which accepts any text after the '%' and may look the zone up as a network interface.
    /// </summary>
    private static bool IsIpv6Literal(ReadOnlySpan<char> literal)
    {
        var percent = literal.IndexOf('%');
        var address = percent < 0 ? literal : literal[..percent];
        if (!IPAddress.TryParse(address, out var ip) || ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        if (percent >= 0)
        {
            foreach (var c in literal[(percent + 1)..])
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('%' or '-' or '.' or '_' or '~'))
                {
                    return false;
                }
            }
        }

        return true;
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

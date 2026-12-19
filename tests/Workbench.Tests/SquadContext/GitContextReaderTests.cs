using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// WB-059: the git context is read from the git folder's files, never by running git. The layouts
/// below are the ones git 2.x writes for a clone (<c>.git/</c>) and for <c>git worktree add</c>
/// (a <c>.git</c> file pointing at <c>&lt;common&gt;/worktrees/&lt;name&gt;</c>, which holds
/// <c>HEAD</c>, <c>commondir</c> and <c>gitdir</c>). They are written by hand so the tests start
/// no process.
/// </summary>
[Trait("Category", "WB-059")]
public sealed class GitContextReaderTests : IDisposable
{
    private const string Token = "ghp_SENTINEL0123456789abcdefSENTINEL";

    private readonly ProjectTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private GitContextReader Reader() => new(_tree.Home);

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    /// <summary>A clone: <c>.git/HEAD</c>, <c>.git/config</c> with an origin.</summary>
    private string Clone(string name, string head = "ref: refs/heads/main\n", string? config = null)
    {
        var root = _tree.Dir(name);
        var git = Path.Combine(root, ".git");
        Write(Path.Combine(git, "HEAD"), head);
        Write(Path.Combine(git, "config"), config ?? """
            [core]
            	repositoryformatversion = 0
            	bare = false
            [remote "origin"]
            	url = https://github.com/example/project.git
            	fetch = +refs/heads/*:refs/remotes/origin/*
            [branch "main"]
            	remote = origin
            	merge = refs/heads/main
            """);
        Directory.CreateDirectory(Path.Combine(git, "refs", "heads"));
        return root;
    }

    /// <summary>A linked worktree of <paramref name="mainRoot"/>, as <c>git worktree add</c> lays it out.</summary>
    private string Worktree(string mainRoot, string name, string branch, bool relativeGitdir = false)
    {
        var root = _tree.Dir(name);
        var admin = Path.Combine(mainRoot, ".git", "worktrees", Path.GetFileName(root));
        Write(Path.Combine(admin, "HEAD"), $"ref: refs/heads/{branch}\n");
        Write(Path.Combine(admin, "commondir"), "../..\n");
        Write(Path.Combine(admin, "gitdir"), Path.Combine(root, ".git") + "\n");
        var pointer = relativeGitdir ? Path.GetRelativePath(root, admin) : admin;
        File.WriteAllText(Path.Combine(root, ".git"), $"gitdir: {pointer}\n");
        return root;
    }

    [Fact]
    public void ANormalCloneGivesItsRootBranchAndOrigin()
    {
        var repo = Clone("repo");
        var folder = _tree.Dir("repo", "src", "app");

        var context = Reader().Read(folder);

        Assert.NotNull(context);
        Assert.Equal(repo, context.RepositoryRoot);
        Assert.Equal(repo, context.WorktreeRoot);
        Assert.False(context.IsLinkedWorktree);
        Assert.Equal("main", context.Branch);
        Assert.Null(context.DetachedAt);
        Assert.Equal("origin", context.RemoteName);
        Assert.Equal("https://github.com/example/project.git", context.RemoteUrl);
        Assert.Null(context.Problem);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinkedWorktreeGivesTheMainRepositoryItsOwnRootAndItsOwnBranch(bool relativeGitdir)
    {
        var main = Clone("main-repo");
        var worktree = Worktree(main, "feature-wt", "feature/info-tab", relativeGitdir);
        var folder = _tree.Dir("feature-wt", "src");

        var context = Reader().Read(folder);

        Assert.NotNull(context);
        Assert.True(context.IsLinkedWorktree);
        Assert.Equal(main, context.RepositoryRoot);
        Assert.Equal(worktree, context.WorktreeRoot);
        Assert.Equal("feature/info-tab", context.Branch);
        Assert.Equal("origin", context.RemoteName);
        Assert.Equal("https://github.com/example/project.git", context.RemoteUrl);

        // The main checkout still reports its own branch.
        Assert.Equal("main", Reader().Read(main)!.Branch);
    }

    [Fact]
    public void ThisRepositorysOwnCheckoutIsRead()
    {
        // A real layout written by git: a clone in CI, a linked worktree for agents working locally.
        var context = new GitContextReader(null).Read(RepositoryLayout.Root);

        Assert.NotNull(context);
        Assert.Null(context.Problem);
        Assert.True(context.Branch is not null || context.DetachedAt is not null);
        Assert.True(File.Exists(Path.Combine(context.RepositoryRoot, "Workbench.sln")) || Directory.Exists(Path.Combine(context.RepositoryRoot, ".git")));
        Assert.True(File.Exists(Path.Combine(context.WorktreeRoot, "Workbench.sln")));
    }

    [Fact]
    public void ADetachedHeadGivesTheAbbreviatedCommit()
    {
        Clone("repo", head: "0123456789ABCDEF0123456789abcdef01234567\n");

        var context = Reader().Read(_tree.Dir("repo"));

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.Equal("0123456789ab", context.DetachedAt);
    }

    [Fact]
    public void AFolderThatIsNotInARepositoryGivesNull()
    {
        Assert.Null(Reader().Read(_tree.Dir("plain", "folder")));
    }

    [Fact]
    public void TheHomeDirectoryIsNeverMatchedAsAnAncestor()
    {
        Write(Path.Combine(_tree.Home, ".git", "HEAD"), "ref: refs/heads/main\n");

        Assert.Null(Reader().Read(_tree.Dir("projects", "thing")));
    }

    [Theory]
    [InlineData("not a ref or a commit\n")]
    [InlineData("")]
    [InlineData("ref: \n")]
    [InlineData("0123456789abcdef\n")]
    public void AGitFolderWithoutAValidHeadIsNotARepository(string head)
    {
        Clone("repo", head: head);

        Assert.Null(Reader().Read(_tree.Dir("repo")));
    }

    [Fact]
    public void TheBranchsOwnRemoteIsPreferredThenOrigin()
    {
        Clone("repo", config: """
            [remote "origin"]
            	url = https://example.com/origin.git
            [remote "upstream"]
            	url = https://example.com/upstream.git
            [branch "main"]
            	remote = upstream
            """);

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("upstream", context.RemoteName);
        Assert.Equal("https://example.com/upstream.git", context.RemoteUrl);
    }

    [Fact]
    public void WithoutOriginTheFirstRemoteIsShownAndWithoutRemotesNone()
    {
        Clone("one", config: "[remote \"fork\"]\n\turl = git@example.com:me/fork.git\n");
        Clone("none", config: "[core]\n\tbare = false\n");

        var one = Reader().Read(_tree.Dir("one"))!;
        var none = Reader().Read(_tree.Dir("none"))!;

        Assert.Equal("fork", one.RemoteName);
        Assert.Equal("example.com:me/fork.git", one.RemoteUrl);
        Assert.Null(none.RemoteName);
        Assert.Null(none.RemoteUrl);
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://x-access-token:{0}@github.com/example/project.git?token={0}#{0}", "https://github.com/example/project.git")]
    [InlineData("gcrypt::https://x-access-token:{0}@github.com/example/project.git", "gcrypt::https://github.com/example/project.git")]
    [InlineData("persistent-https::https://{0}@github.com/example/project", "persistent-https::https://github.com/example/project")]
    public void TheRemoteUrlNeverCarriesTheUserOrToken(string written, string shown)
    {
        var url = string.Format(CultureInfo.InvariantCulture, written, Token);
        Clone("repo", config: $"[remote \"origin\"]\n\turl = {url}\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal(shown, context.RemoteUrl);
        Assert.DoesNotContain(Token, context.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("x-access-token", context.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Git's remote-helper form, <c>&lt;transport&gt;::&lt;address&gt;</c>: the transport is kept
    /// and the address loses its user information like any other URL, however many prefixes there
    /// are. Bishop's review of #218 (R1) found the first two shown with the token.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("gcrypt::https://user:SECRET@host.example/r.git", "gcrypt::https://host.example/r.git")]
    [InlineData("persistent-https::https://SECRET@host.example/r", "persistent-https::https://host.example/r")]
    [InlineData("hg::https://u:SECRET@host.example/r?t=SECRET#SECRET", "hg::https://host.example/r")]
    [InlineData("codecommit::us-east-1://SECRET@repo", "codecommit::us-east-1://repo")]
    [InlineData("gcrypt::user:SECRET@host.example:r.git", "gcrypt::host.example:r.git")]
    [InlineData("a::b+c::https://SECRET@host.example/r", "a::b+c::https://host.example/r")]
    [InlineData("ext::sshpass -p SECRET ssh host.example %S r", "ext::(hidden)")]
    [InlineData("gcrypt::/srv/repos/r.git", "gcrypt::/srv/repos/r.git")]
    public void RemoteHelperUrlsKeepTheTransportAndLoseTheCredentials(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Security", "SEC-13")]
    public void ThousandsOfRemoteHelperPrefixesStillLoseTheCredentials()
    {
        // 600 prefixes keep the token before the 2048 cut, so only peeling every prefix hides it;
        // 20,000 prove the loop neither recurses nor grows the result past the cap.
        var some = string.Concat(Enumerable.Repeat("x::", 600));
        var many = string.Concat(Enumerable.Repeat("x::", 20_000));

        var peeled = GitContextReader.SanitizeRemoteUrl(some + "https://SECRET@host.example/r");
        var sanitized = GitContextReader.SanitizeRemoteUrl(many + "https://SECRET@host.example/r");

        Assert.Equal(some + "https://host.example/r", peeled);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
        Assert.True(sanitized.Length <= GitContextReader.MaxUrlLength);
    }

    /// <summary>
    /// Fails closed: when what is left after the user information is not a host (and optional
    /// port), or the URL holds a control character, the URL is hidden rather than shown as written.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://user:SECRET@host.example\\o\\r.git", "https://(hidden)")]
    [InlineData("https://user:pa/SECRET@host.example/r", "https://(hidden)")]
    [InlineData("https://u:SECRET@host example/r", "https://(hidden)")]
    [InlineData("https://u:SECRET@[::1/r", "https://(hidden)")]
    [InlineData("a b://u:SECRET@host.example/r", "(hidden)")]
    [InlineData("https://host.example/r\nhttps://u:SECRET@host.example/r", "(hidden)")]
    [InlineData("https://[user:pa]/SECRET@host.example/r", "https://(hidden)")]
    [InlineData("ssh://[git:tok]/SECRET@host.example/r", "ssh://(hidden)")]
    public void AUrlThatCannotBeReadWithConfidenceIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bracketed host is shown only when it is an IPv6 address, with a zone of unreserved
    /// characters at most. Anything else in brackets may be user information (<c>[user:pa]</c>).
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://[user:pa]/SECRET@host.example/r", "https://(hidden)")]
    [InlineData("ssh://[git:tok]/SECRET@host.example/r", "ssh://(hidden)")]
    [InlineData("https://[a b]/r", "https://(hidden)")]
    [InlineData("https://u:SECRET@[192.0.2.1]/r", "https://(hidden)")]
    [InlineData("https://[fe80::1%user:pa]/SECRET@host.example/r", "https://(hidden)")]
    [InlineData("https://[fe80::1%25en 0]/r", "https://(hidden)")]
    [InlineData("[git:SECRET]:r", "(hidden)")]
    public void ABracketedHostThatIsNotAnIpv6AddressIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Git reads an address as scp-like once a ':' comes before the first '/', and a ':' inside
    /// brackets counts, so <c>[git:SECRET]/x:r</c> goes over SSH to host <c>git:SECRET</c>. A host
    /// that starts with '[' is checked wherever its ':' is, not shown as a local path. Kane's
    /// re-review of #218 at 61dc873 found the first four shown as written.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[git:SECRET]/x:r", "(hidden)")]
    [InlineData("[user:pa]/SECRET@host.example:r", "(hidden)")]
    [InlineData("git@[user:pa]/SECRET@h:r", "(hidden)")]
    [InlineData("x::[git:SECRET]/y:r", "x::(hidden)")]
    [InlineData("git@[user]/SECRET@h:r", "(hidden)")]
    [InlineData("[::1]/SECRET@h:r", "(hidden)")]
    public void AnScpHostThatStartsWithABracketIsCheckedWhereverItsColonIs(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// An '@' inside the brackets is part of git's host, so <c>[a@git:SECRET]/x:r</c> goes over
    /// SSH as <c>a@git:SECRET</c> (git 2.56.1, checked with a GIT_SSH_COMMAND stub). Kane's and
    /// Bishop's re-reviews of #218 at 5e1d37a found each of these shown with the '[' and the user
    /// part cut off. Under the allow-list none of them is an allowed shape, so all are hidden.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[a@git:SECRET]/x:r", "(hidden)")]
    [InlineData("[a@git:SECRET]:r", "(hidden)")]
    [InlineData("git@[a@git:SECRET]/x:r", "(hidden)")]
    [InlineData("[a:b@git:SECRET]/x:r", "(hidden)")]
    [InlineData("[a@b@git:SECRET]/x:r", "(hidden)")]
    [InlineData("[fe80::1%en0@git:SECRET]/x:r", "(hidden)")]
    [InlineData("x::[a@git:SECRET]/y:r", "x::(hidden)")]
    [InlineData("[u@h:SECRET]/o/r.git", "(hidden)")]
    [InlineData("a@[git@h:SECRET]/y:r", "(hidden)")]
    public void AnAtSignInsideTheBracketsDoesNotSkipTheBracketCheck(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// The brackets of an scp-like host must hold an IPv6 address even when nothing follows them,
    /// so the "only ':' may follow" rule cannot hide these on its own. Kane's re-review of #218 at
    /// 5e1d37a found both shown with the IPv6 check removed.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[git:SECRET]", "(hidden)")]
    [InlineData("git@[u:SECRET]", "(hidden)")]
    public void BracketsWithNothingAfterThemMustHoldAnIpv6Address(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// A bracketed host with no ']' is not a host: git sends <c>[a@git</c> to SSH as the host for
    /// the first row. It is hidden, and reading it does not throw.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[a@git:SECRET/x:r", "(hidden)")]
    [InlineData("git@[a@git:SECRET", "(hidden)")]
    public void ABracketedHostWithoutItsClosingBracketIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Git looks for <c>@[</c> before a leading '[', so in these the first bracket pair is user
    /// information: git sends <c>[::1]:SECRET@::2</c> and <c>[::1]:a@git:SECRET</c> to SSH
    /// (git 2.56.1, GIT_SSH_COMMAND stub). Bishop's review of #218 at 4207f39 found all five
    /// shown as written. The allow-list hides them because the address has two '[' and two ']'.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[::1]:SECRET@[::2]:r", "(hidden)")]
    [InlineData("[::1]:a@[git:SECRET]/x:r", "(hidden)")]
    [InlineData("[::1]:a@[b:SECRET]:r", "(hidden)")]
    [InlineData("[::1]:@[x:SECRET]:r", "(hidden)")]
    [InlineData("x::[::1]:a@[b:SECRET]:r", "x::(hidden)")]
    public void AnIpv6BracketBeforeALaterAtBracketIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule: an address with a '[' holds exactly one '[' and one ']', the ']' after the
    /// '['. A second pair anywhere, in the host, the user part or the path, hides it.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[::1]:SECRET@[::2]:r", "(hidden)")]
    [InlineData("[::2]:z@[::1]:r", "(hidden)")]
    [InlineData("[[::1]]:r", "(hidden)")]
    [InlineData("[::1]]:SECRET@h:r", "(hidden)")]
    [InlineData("[::1]:o/[SECRET].git", "(hidden)")]
    [InlineData("https://[::1]/[SECRET]", "https://(hidden)")]
    [InlineData("]SECRET@[::1:r", "(hidden)")]
    public void ABracketedRemoteMustHoldExactlyOneBracketPair(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule, first half: no second '[' after the first. This row has a single ']', so
    /// only the second-'[' check hides it; without that check the address is shown whole, with the
    /// text after the later '['.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[::1]:a@[git:SECRET", "(hidden)")]
    public void ABracketedRemoteWithASecondOpeningBracketIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule, second half: no second ']' after the first. These rows have a single '[',
    /// so only the second-']' check hides them; without that check they are shown as written.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[::1]:o/x]", "(hidden)")]
    [InlineData("https://[::1]/x]", "https://(hidden)")]
    public void ABracketedRemoteWithASecondClosingBracketIsHidden(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule: the text between the brackets, before any '%', parses with
    /// <see cref="System.Net.IPAddress.TryParse(string, out System.Net.IPAddress?)"/> as an IPv6
    /// address. An IPv4 address, a name or user information is hidden.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[git:SECRET]:r", "(hidden)")]
    [InlineData("git@[u:SECRET]:r", "(hidden)")]
    [InlineData("https://[user:SECRET]/r", "https://(hidden)")]
    [InlineData("[::1/64]:SECRET", "(hidden)")]
    [InlineData("[192.0.2.1]:SECRET", "(hidden)")]
    [InlineData("https://[192.0.2.1]/SECRET", "https://(hidden)")]
    public void TheBracketsMustHoldAnIpv6Address(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule: a zone after the '%' holds only letters, digits and <c>%-._~</c>.
    /// <see cref="System.Net.IPAddress.TryParse(string, out System.Net.IPAddress?)"/> accepts any
    /// text there, so the zone is checked on its own.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[fe80::1%u:SECRET]:r", "(hidden)")]
    [InlineData("[fe80::1%en 0]:SECRET", "(hidden)")]
    [InlineData("https://[fe80::1%u@SECRET]/r", "https://(hidden)")]
    [InlineData("https://[fe80::1%25en0/SECRET]/r", "https://(hidden)")]
    public void TheIpv6ZoneHoldsOnlyUnreservedCharacters(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule: the user part before the '[' is empty, or a user name and an '@', and the
    /// name has no ':', '/', '\', '?', '#' or white space. A password (<c>u:pw@</c>) is no longer
    /// stripped and shown: the whole remote is hidden.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("u:SECRET@[::1]:r", "(hidden)")]
    [InlineData("https://u:SECRET@[::1]/r", "https://(hidden)")]
    [InlineData("https://u:pw@[::ffff:192.0.2.1]:443/r", "https://(hidden)")]
    [InlineData("https://u:pw@[fe80::1%25en0]/r", "https://(hidden)")]
    [InlineData("a/SECRET@[::1]:r", "(hidden)")]
    [InlineData("a\\SECRET@[::1]:r", "(hidden)")]
    [InlineData("https://u?SECRET@[::1]/r", "https://(hidden)")]
    [InlineData("https://u#SECRET@[::1]/r", "https://(hidden)")]
    [InlineData("a SECRET@[::1]:r", "(hidden)")]
    [InlineData("SECRET[::1]:r", "(hidden)")]
    [InlineData("https://SECRET[::1]/r", "https://(hidden)")]
    public void TheUserPartBeforeTheBracketHasNoDelimiters(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>Allow-list rule: the user part has a single '@', the one before the '['.</summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("a@SECRET@[::1]:r", "(hidden)")]
    [InlineData("https://u@SECRET@[::1]/r", "https://(hidden)")]
    [InlineData("@SECRET@[::1]:r", "(hidden)")]
    public void TheUserPartHasASingleAtSign(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>Allow-list rule: a URL's port after the ']' is a ':' and one or more digits.</summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://[::1]:SECRET@h/r", "https://(hidden)")]
    [InlineData("ssh://[::1]:22SECRET/r", "ssh://(hidden)")]
    [InlineData("https://[::1]:/SECRET", "https://(hidden)")]
    public void ABracketedHostsPortIsDigits(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// Allow-list rule: after the ']' a URL has only an optional port and then its '/' path, and an
    /// scp-like address has its path ':' straight away. Anything else after the ']' hides it.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://[::1]SECRET@h/r", "https://(hidden)")]
    [InlineData("https://[::1]\\SECRET@h/r", "https://(hidden)")]
    [InlineData("https://[::1]?SECRET", "https://(hidden)")]
    [InlineData("https://[::1]:22", "https://(hidden)")]
    [InlineData("[::1]/SECRET@h:r", "(hidden)")]
    [InlineData("[::1]SECRET:r", "(hidden)")]
    [InlineData("u@[::1]", "(hidden)")]
    public void OnlyAPortAndPathOrAPathColonFollowTheBracket(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
    }

    /// <summary>
    /// A remote with a '[' that is not an allowed shape is shown as a local path only when it has
    /// no ':' and no '@', so it holds neither a host nor user information.
    /// </summary>
    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("[draft]/r.git", "[draft]/r.git")]
    [InlineData("/srv/[x]/r.git", "/srv/[x]/r.git")]
    [InlineData("/srv/a@[SECRET]/repo", "(hidden)")]
    [InlineData("./a@[x]/SECRET", "(hidden)")]
    [InlineData("[x]:SECRET", "(hidden)")]
    [InlineData("/srv/[x]/r:SECRET", "(hidden)")]
    public void ABracketedLocalPathIsShownOnlyWithoutAColonOrAnAtSign(string url, string expected)
    {
        var sanitized = GitContextReader.SanitizeRemoteUrl(url);

        Assert.Equal(expected, sanitized);
        if (expected == GitContextReader.HiddenUrl)
        {
            Assert.DoesNotContain("SECRET", sanitized, StringComparison.Ordinal);
        }
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("user@:path", "(hidden)")]
    [InlineData("SECRET@:r.git", "(hidden)")]
    public void AnScpAddressWithAnEmptyHostIsHidden(string url, string expected)
    {
        Assert.Equal(expected, GitContextReader.SanitizeRemoteUrl(url));
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://[::1]x/r", "https://(hidden)")]
    [InlineData("https://u:SECRET@[::1]9/r", "https://(hidden)")]
    public void APortThatDoesNotFollowAColonIsHidden(string url, string expected)
    {
        Assert.Equal(expected, GitContextReader.SanitizeRemoteUrl(url));
    }

    [Theory]
    [InlineData("ssh://git@[::1]:22/o/r.git", "ssh://[::1]:22/o/r.git")]
    [InlineData("git@[fe80::1]:o/r.git", "[fe80::1]:o/r.git")]
    [InlineData("[::1]:o/r.git", "[::1]:o/r.git")]
    [InlineData("[fe80::1%en0]:o/r.git", "[fe80::1%en0]:o/r.git")]
    [InlineData("git@[::1]:o@x/r.git", "[::1]:o@x/r.git")]
    [InlineData("ssh://[::1]:22/o/r.git", "ssh://[::1]:22/o/r.git")]
    [InlineData("[draft]/r.git", "[draft]/r.git")]
    [InlineData("https://[::1]/o/r.git", "https://[::1]/o/r.git")]
    [InlineData("https://u@[::ffff:192.0.2.1]:443/r?t=x#y", "https://[::ffff:192.0.2.1]:443/r")]
    [InlineData("https://u@[fe80::1%25en0]/r", "https://[fe80::1%25en0]/r")]
    [InlineData("C:\\repos\\r.git", "C:\\repos\\r.git")]
    [InlineData("C:/repos/r.git", "C:/repos/r.git")]
    [InlineData("/srv/my repos/r.git", "/srv/my repos/r.git")]
    public void IpLiteralsDrivePathsAndLocalPathsAreShownAsWritten(string url, string expected)
    {
        Assert.Equal(expected, GitContextReader.SanitizeRemoteUrl(url));
    }

    [Theory]
    [Trait("Security", "SEC-13")]
    [InlineData("https://user:token@github.com/o/r.git", "https://github.com/o/r.git")]
    [InlineData("https://token@github.com/o/r.git", "https://github.com/o/r.git")]
    [InlineData("https://us@er:p@ss@host.example/p", "https://host.example/p")]
    [InlineData("http://user:pw@host:8080/a/b?x=1#y", "http://host:8080/a/b")]
    [InlineData("ssh://git@host.example:22/o/r.git", "ssh://host.example:22/o/r.git")]
    [InlineData("git@github.com:o/r.git", "github.com:o/r.git")]
    [InlineData("user:tok@host:path/r.git", "host:path/r.git")]
    [InlineData("https://github.com/o/r.git", "https://github.com/o/r.git")]
    [InlineData("/srv/repos/a@b/r.git", "/srv/repos/a@b/r.git")]
    [InlineData("../other", "../other")]
    [InlineData("file:///srv/r.git", "file:///srv/r.git")]
    public void UserInformationQueryAndFragmentAreStripped(string url, string expected)
    {
        Assert.Equal(expected, GitContextReader.SanitizeRemoteUrl(url));
    }

    [Fact]
    public void IncludesInTheConfigAreNotFollowed()
    {
        var included = Path.Combine(_tree.Dir("elsewhere"), "included.gitconfig");
        File.WriteAllText(included, "[remote \"origin\"]\n\turl = https://included.example/should-not-appear.git\n");
        Clone("repo", config: $"[include]\n\tpath = {included}\n[includeIf \"gitdir:/\"]\n\tpath = {included}\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("main", context.Branch);
        Assert.Null(context.RemoteUrl);
    }

    [Fact]
    public void CommandsTheConfigNamesAreNeverRun()
    {
        // core.fsmonitor, core.sshCommand and a credential helper all name a command that git
        // would run. The reader runs nothing, so the marker is never written.
        var marker = Path.Combine(_tree.Home, "ran.txt");
        var script = Path.Combine(_tree.Dir("bin"), OperatingSystem.IsWindows() ? "hook.cmd" : "hook.sh");
        File.WriteAllText(script, OperatingSystem.IsWindows() ? $"echo ran > \"{marker}\"\r\n" : $"#!/bin/sh\necho ran > '{marker}'\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        Clone("repo", config: $"""
            [core]
            	fsmonitor = {script}
            	sshCommand = {script}
            	hooksPath = {Path.GetDirectoryName(script)}
            [credential]
            	helper = !{script}
            [remote "origin"]
            	url = https://example.com/r.git
            """);

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("main", context.Branch);
        Assert.Equal("https://example.com/r.git", context.RemoteUrl);
        Assert.False(File.Exists(marker), "the reader ran a command named by the repository's config");
    }

    [Fact]
    public void AConfigLargerThanTheCapIsNotUsedButTheBranchStillIs()
    {
        var padding = new string('#', GitContextReader.MaxFileBytes);
        Clone("repo", config: $"[remote \"origin\"]\n\turl = https://example.com/r.git\n{padding}\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("main", context.Branch);
        Assert.Null(context.RemoteUrl);
    }

    [Fact]
    public void AHeadThatIsALinkIsNotFollowed()
    {
        var target = Path.Combine(_tree.Dir("elsewhere"), "HEAD");
        File.WriteAllText(target, "ref: refs/heads/main\n");
        var repo = _tree.Dir("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        File.CreateSymbolicLink(Path.Combine(repo, ".git", "HEAD"), target);

        Assert.Null(Reader().Read(repo));
    }

    [Fact]
    public void ADotGitThatIsALinkIsReportedNotFollowed()
    {
        var real = Clone("real");
        var repo = _tree.Dir("linked");
        Directory.CreateSymbolicLink(Path.Combine(repo, ".git"), Path.Combine(real, ".git"));

        var context = Reader().Read(repo);

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.NotNull(context.Problem);
    }

    [Fact]
    public void AGitFileThatNamesNoFolderIsReported()
    {
        var repo = _tree.Dir("repo");
        File.WriteAllText(Path.Combine(repo, ".git"), "not a pointer\n");
        var missing = _tree.Dir("missing");
        File.WriteAllText(Path.Combine(missing, ".git"), $"gitdir: {Path.Combine(_tree.Home, "nowhere")}\n");

        Assert.NotNull(Reader().Read(repo)!.Problem);
        Assert.NotNull(Reader().Read(missing)!.Problem);
    }

    [Fact]
    public async Task AHeadThatIsASpecialFileIsRefusedWithoutBlocking()
    {
        var repo = _tree.Dir("repo");
        var git = Directory.CreateDirectory(Path.Combine(repo, ".git")).FullName;
        using var keep = CreateSpecialFile(Path.Combine(git, "HEAD"));

        var read = Task.Run(() => Reader().Read(repo), TestContext.Current.CancellationToken);
        var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.True(ReferenceEquals(finished, read), "reading a FIFO HEAD blocked");
        Assert.Null(await read);
    }

    /// <summary>
    /// A <c>gitdir:</c> pointer with a control character in it is reported, not followed, even
    /// when a folder of that exact name exists and holds a valid HEAD. Unix only: Windows does not
    /// allow control characters in file names.
    /// </summary>
    [Fact]
    public void AGitdirPointerWithAControlCharacterIsReportedNotFollowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not allow control characters in file names.");
        var real = Clone("real\u0007git");
        var repo = _tree.Dir("repo");
        File.WriteAllText(Path.Combine(repo, ".git"), $"gitdir: {Path.Combine(real, ".git")}\n");

        var context = Reader().Read(repo);

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.Null(context.RemoteUrl);
        Assert.NotNull(context.Problem);
    }

    /// <summary>
    /// A <c>commondir</c> with a control character in it is not followed: the worktree's own git
    /// folder stays the common one, so the config in the named folder is never read. Unix only.
    /// </summary>
    [Fact]
    public void ACommondirWithAControlCharacterIsNotFollowed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows does not allow control characters in file names.");
        var common = Clone("common\u0007repo");
        var admin = _tree.Dir("admin");
        Write(Path.Combine(admin, "HEAD"), "ref: refs/heads/feature\n");
        Write(Path.Combine(admin, "commondir"), Path.Combine(common, ".git") + "\n");
        var root = _tree.Dir("wt");
        File.WriteAllText(Path.Combine(root, ".git"), $"gitdir: {admin}\n");

        var context = Reader().Read(root)!;

        Assert.Equal("feature", context.Branch);
        Assert.False(context.IsLinkedWorktree);
        Assert.Equal(root, context.RepositoryRoot);
        Assert.Null(context.RemoteUrl);
    }

    [Fact]
    public async Task AGitFileThatIsASpecialFileIsReportedWithoutBlocking()
    {
        var repo = _tree.Dir("repo");
        using var keep = CreateSpecialFile(Path.Combine(repo, ".git"));

        var read = Task.Run(() => Reader().Read(repo), TestContext.Current.CancellationToken);
        var finished = await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));
        Assert.True(ReferenceEquals(finished, read), "reading a FIFO .git blocked");
        var context = await read;
        Assert.NotNull(context);
        Assert.Equal("The .git file could not be read.", context.Problem);
        Assert.Null(context.Branch);
    }

    /// <summary>
    /// A <c>.git</c> file larger than the cap, or a link to a <c>.git</c> file, is reported as
    /// unreadable and never followed, even when it would name a real git folder.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGitFileThatIsTooLargeOrALinkIsReportedNotFollowed(bool link)
    {
        var real = Clone("real");
        var repo = _tree.Dir("repo");
        var pointer = $"gitdir: {Path.Combine(real, ".git")}\n";
        if (link)
        {
            var target = Path.Combine(_tree.Dir("elsewhere"), "dotgit");
            File.WriteAllText(target, pointer);
            File.CreateSymbolicLink(Path.Combine(repo, ".git"), target);
        }
        else
        {
            File.WriteAllText(Path.Combine(repo, ".git"), pointer + new string('#', GitContextReader.MaxFileBytes));
        }

        var context = Reader().Read(repo);

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.Equal("The .git file could not be read.", context.Problem);
    }

    /// <summary>
    /// Repository-controlled display text is capped: a branch or remote name at
    /// <see cref="GitContextReader.MaxNameLength"/> characters, a remote URL at
    /// <see cref="GitContextReader.MaxUrlLength"/>, each ending in an ellipsis when cut.
    /// </summary>
    [Fact]
    public void LongBranchRemoteNamesAndUrlsAreCutWithAnEllipsis()
    {
        var branch = new string('b', GitContextReader.MaxNameLength + 50);
        var remote = new string('r', GitContextReader.MaxNameLength + 50);
        var url = "https://host.example/" + new string('p', GitContextReader.MaxUrlLength + 50);
        Clone("repo", head: $"ref: refs/heads/{branch}\n", config: $"[remote \"{remote}\"]\n\turl = {url}\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal(GitContextReader.MaxNameLength, context.Branch!.Length);
        Assert.EndsWith("…", context.Branch, StringComparison.Ordinal);
        Assert.Equal(GitContextReader.MaxNameLength, context.RemoteName!.Length);
        Assert.EndsWith("…", context.RemoteName, StringComparison.Ordinal);
        Assert.Equal(GitContextReader.MaxUrlLength, context.RemoteUrl!.Length);
        Assert.EndsWith("…", context.RemoteUrl, StringComparison.Ordinal);
        Assert.StartsWith("https://host.example/ppp", context.RemoteUrl, StringComparison.Ordinal);
    }

    /// <summary>
    /// Git accepts only the exact, lower-case <c>gitdir:</c> prefix. Any other spelling, and an
    /// empty pointer, is reported and never followed, even when the rest of the line names a real
    /// git folder.
    /// </summary>
    [Theory]
    [InlineData("GITDIR: {0}")]
    [InlineData("Gitdir: {0}")]
    [InlineData("gitdir:   ")]
    public void AGitFileThatIsNotAnExactGitdirPointerIsReportedNotFollowed(string line)
    {
        var real = Clone("real");
        var repo = _tree.Dir("repo");
        File.WriteAllText(Path.Combine(repo, ".git"), string.Format(CultureInfo.InvariantCulture, line, Path.Combine(real, ".git")) + "\n");

        var context = Reader().Read(repo);

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.Equal("The .git file does not name a git folder.", context.Problem);
    }

    /// <summary>
    /// <see cref="IGitContextReader.Read"/> never throws for what it finds in the git folder: an
    /// unexpected error while reading is reported as an unreadable git folder. The fault is put in
    /// with the <see cref="RegularFile"/> test seam, which Windows never reaches.
    /// </summary>
    [Fact]
    public void AnErrorWhileReadingTheGitFolderIsReportedAsUnreadable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows opens the file without the native calls the seam replaces.");
        var repo = Clone("repo");

        GitContext? context;
        using (RegularFile.UseCalls(new ThrowingCalls()))
        {
            context = Reader().Read(repo);
        }

        Assert.NotNull(context);
        Assert.Null(context.Branch);
        Assert.Null(context.RemoteUrl);
        Assert.Equal("The repository's git folder could not be read.", context.Problem);
    }

    private sealed class ThrowingCalls : RegularFile.IUnixCalls
    {
        public int Open(byte[] path, int flags) => throw new ArgumentException("A path the platform refused.");

        public int FStat(int fd, byte[] buffer, bool isMacOS) => throw new ArgumentException("Not reached.");
    }

    [Fact]
    public void ARelativeFolderIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Reader().Read("repo"));
    }

    [Fact]
    public void BranchNamesAreReturnedAsWrittenForTheEscaperToShow()
    {
        Clone("repo", head: "ref: refs/heads/<b>bold</b>\u202Eevil\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("<b>bold</b>\u202Eevil", context.Branch);
    }

    [Fact]
    public void ControlCharactersInHeadMakeItInvalid()
    {
        Assert.False(GitContextReader.TryParseHead("ref: refs/heads/a\u0007b", out _, out _));
        Assert.True(GitContextReader.TryParseHead("\uFEFFref: refs/heads/main\r\n", out var branch, out _));
        Assert.Equal("main", branch);
    }

    /// <summary>
    /// A FIFO on Unix; a Unix domain socket file on Windows, which has no FIFOs. The socket is
    /// returned because disposing it deletes its file, so it must outlive the read.
    /// </summary>
    private static Socket? CreateSpecialFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Bind(new UnixDomainSocketEndPoint(path));
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        using var mkfifo = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { path } })
            ?? throw new InvalidOperationException("mkfifo did not start.");
        mkfifo.WaitForExit();
        Assert.Equal(0, mkfifo.ExitCode);
        return null;
    }
}

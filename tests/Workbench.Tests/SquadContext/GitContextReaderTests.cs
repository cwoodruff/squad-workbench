using System.Diagnostics;
using System.Net.Sockets;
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

    [Fact]
    public void TheRemoteUrlNeverCarriesTheUserOrToken()
    {
        Clone("repo", config: $"[remote \"origin\"]\n\turl = https://x-access-token:{Token}@github.com/example/project.git?token={Token}#{Token}\n");

        var context = Reader().Read(_tree.Dir("repo"))!;

        Assert.Equal("https://github.com/example/project.git", context.RemoteUrl);
        Assert.DoesNotContain(Token, context.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("x-access-token", context.ToString(), StringComparison.Ordinal);
    }

    [Theory]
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

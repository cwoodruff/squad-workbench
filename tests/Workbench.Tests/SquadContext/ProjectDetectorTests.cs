using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Detecting a Squad project and its repository root (WB-023, spec 2.14): the walk goes from the
/// chosen folder up to the repository root, never further, and never matches the home directory.
/// </summary>
public sealed class ProjectDetectorTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public async Task SquadDirectoryAtTheRepositoryRootMakesASquadProject()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        var folder = _tree.Dir("repo", "src", "app");

        var project = (await DetectAsync(folder)).Project;

        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Equal(repo, project.RepositoryRoot);
        Assert.Equal(repo, project.SquadMarkerDirectory);
        Assert.Equal(folder, project.WorkingDirectory);
    }

    [Fact]
    public async Task SquadAgentFileAloneMakesASquadProject()
    {
        var repo = _tree.SquadAgentFile(_tree.GitRepository(_tree.Dir("repo")));

        var project = (await DetectAsync(repo)).Project;

        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Equal(repo, project.SquadMarkerDirectory);
    }

    [Fact]
    public async Task MarkerBetweenTheFolderAndTheRootCounts()
    {
        _tree.GitRepository(_tree.Dir("repo"));
        var inner = _tree.SquadDirectory(_tree.Dir("repo", "packages", "team"));
        var folder = _tree.Dir("repo", "packages", "team", "src");

        var project = (await DetectAsync(folder)).Project;

        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Equal(inner, project.SquadMarkerDirectory);
    }

    [Fact]
    public async Task AWorktreeGitFileMarksTheRepositoryRoot()
    {
        var worktree = _tree.GitWorktree(_tree.Dir("outer", "worktree"));
        _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("outer")));
        var folder = _tree.Dir("outer", "worktree", "src");

        var project = (await DetectAsync(folder)).Project;

        Assert.Equal(worktree, project.RepositoryRoot);
        Assert.Equal(ProjectKind.Plain, project.Kind);
    }

    [Fact]
    public async Task PlainRepositoryIsPlain()
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));

        var detection = await DetectAsync(_tree.Dir("repo", "src"));

        Assert.Equal(ProjectKind.Plain, detection.Project.Kind);
        Assert.Equal(repo, detection.Project.RepositoryRoot);
        Assert.Null(detection.Project.SquadMarkerDirectory);
        Assert.Null(detection.Selection.Agent);
        Assert.Equal(SelectionSource.Default, detection.Selection.AgentSource);
    }

    /// <summary>Acceptance criterion: a Squad marker in an unrelated parent folder is not picked up.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SquadMarkerAboveTheRepositoryRootIsNotPickedUp(bool agentFileToo)
    {
        var parent = _tree.SquadDirectory(_tree.Dir("work"));
        if (agentFileToo)
        {
            _tree.SquadAgentFile(parent);
        }

        var repo = _tree.GitRepository(_tree.Dir("work", "repo"));

        var detection = await DetectAsync(_tree.Dir("work", "repo", "src"));

        Assert.Equal(ProjectKind.Plain, detection.Project.Kind);
        Assert.Equal(repo, detection.Project.RepositoryRoot);
        Assert.Null(detection.Selection.Agent);
    }

    /// <summary>Acceptance criterion, without a repository: only the chosen folder itself counts.</summary>
    [Fact]
    public async Task WithoutARepositoryAParentMarkerIsNotPickedUp()
    {
        _tree.SquadAgentFile(_tree.SquadDirectory(_tree.Dir("work")));
        var folder = _tree.Dir("work", "scratch");

        var project = (await DetectAsync(folder)).Project;

        Assert.Equal(ProjectKind.Plain, project.Kind);
        Assert.Null(project.RepositoryRoot);
    }

    [Fact]
    public async Task WithoutARepositoryAMarkerInTheFolderItselfCounts()
    {
        var folder = _tree.SquadDirectory(_tree.Dir("scratch"));

        var project = (await DetectAsync(folder)).Project;

        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Null(project.RepositoryRoot);
    }

    /// <summary>
    /// A dotfiles repository in the home directory, with a Squad team in it, must not turn every
    /// folder below home into part of that repository or a Squad project.
    /// </summary>
    [Fact]
    public async Task TheHomeDirectoryIsNeverMatchedAsAnAncestor()
    {
        _tree.SquadAgentFile(_tree.SquadDirectory(_tree.GitRepository(_tree.Home)));
        _tree.ProjectFile(_tree.Home, """{ "agent": "home-agent" }""");
        var folder = _tree.Dir("projects", "app");

        var detection = await DetectAsync(folder);

        Assert.Equal(ProjectKind.Plain, detection.Project.Kind);
        Assert.Null(detection.Project.RepositoryRoot);
        Assert.Null(detection.Selection.Agent);
        Assert.Empty(detection.Selection.Warnings);
    }

    [Fact]
    public async Task TheHomeDirectoryItselfCanBeChosen()
    {
        _tree.SquadDirectory(_tree.GitRepository(_tree.Home));

        var project = (await DetectAsync(_tree.Home)).Project;

        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Equal(_tree.Home, project.RepositoryRoot);
    }

    [Fact]
    public async Task TheWorkingDirectoryIsTheRealPath()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        var link = Path.Combine(_tree.Dir("links"), "to-repo");
        Directory.CreateSymbolicLink(link, repo);

        var project = (await DetectAsync(link)).Project;

        Assert.Equal(repo, project.WorkingDirectory);
        Assert.Equal(repo, project.RepositoryRoot);
        Assert.Equal(ProjectKind.Squad, project.Kind);
    }

    /// <summary>
    /// A link inside a plain repository that points into a Squad repository is judged by where it
    /// leads, not by the repository it sits in.
    /// </summary>
    [Fact]
    public async Task ALinkIsJudgedByItsTarget()
    {
        _tree.GitRepository(_tree.Dir("plain"));
        var squad = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("squad")));
        var link = Path.Combine(_tree.Dir("plain", "vendor"), "squad");
        Directory.CreateSymbolicLink(link, squad);

        var project = (await DetectAsync(link)).Project;

        Assert.Equal(squad, project.RepositoryRoot);
        Assert.Equal(ProjectKind.Squad, project.Kind);
    }

    [Fact]
    public async Task ARelativeFolderIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _tree.Detector().DetectAsync(new ProjectDetectionRequest("repo"), Ct));
    }

    [Fact]
    public async Task AMissingFolderIsRefused()
    {
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
            _tree.Detector().DetectAsync(new ProjectDetectionRequest(Path.Combine(_tree.Home, "missing")), Ct));
    }

    private Task<ProjectDetection> DetectAsync(string folder) =>
        _tree.Detector().DetectAsync(new ProjectDetectionRequest(folder), Ct);
}

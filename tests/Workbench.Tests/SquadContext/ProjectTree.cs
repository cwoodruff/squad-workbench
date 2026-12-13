using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// A disposable folder tree for project detection tests. Its root stands in for the user's home
/// directory, so the walk never reaches the real home or anything above the test's own folder.
/// </summary>
internal sealed class ProjectTree : IDisposable
{
    private static readonly string LinkedFixture = RepositoryLayout.PathOf("tests", "fixtures", "squad", "linked", "project");

    public ProjectTree()
    {
        Home = RealPath.Resolve(Directory.CreateTempSubdirectory("wb-home-").FullName);
    }

    /// <summary>The tree's root, given to the detector as the home directory.</summary>
    public string Home { get; }

    /// <summary>A detector whose home directory is <see cref="Home"/>.</summary>
    public ProjectDetector Detector() => new(Home);

    /// <summary>Creates (if needed) and returns a directory under <see cref="Home"/>.</summary>
    public string Dir(params string[] segments)
    {
        var path = Path.Combine([Home, .. segments]);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>Makes <paramref name="directory"/> a repository root with a <c>.git</c> directory.</summary>
    public string GitRepository(string directory)
    {
        Inside(directory);
        Directory.CreateDirectory(Path.Combine(directory, ".git"));
        return directory;
    }

    /// <summary>Makes <paramref name="directory"/> a worktree root with a <c>.git</c> file.</summary>
    public string GitWorktree(string directory)
    {
        Inside(directory);
        File.WriteAllText(Path.Combine(directory, ".git"), "gitdir: /elsewhere/.git/worktrees/wt\n");
        return directory;
    }

    /// <summary>
    /// Puts the Squad 2.0.0 fixture's <c>.squad/config.json</c> in <paramref name="directory"/>
    /// (WB-014, linked project).
    /// </summary>
    public string SquadDirectory(string directory)
    {
        Inside(directory);
        var squad = Directory.CreateDirectory(Path.Combine(directory, ".squad")).FullName;
        File.Copy(Path.Combine(LinkedFixture, ".squad", "config.json"), Path.Combine(squad, "config.json"));
        return directory;
    }

    /// <summary>
    /// Puts the Squad 2.0.0 fixture's <c>.github/agents/squad.agent.md</c> in
    /// <paramref name="directory"/>, with no <c>.squad/</c>.
    /// </summary>
    public string SquadAgentFile(string directory)
    {
        Inside(directory);
        var agents = Directory.CreateDirectory(Path.Combine(directory, ".github", "agents")).FullName;
        File.Copy(
            Path.Combine(LinkedFixture, ".github", "agents", "squad.agent.md"),
            Path.Combine(agents, "squad.agent.md"));
        return directory;
    }

    /// <summary>Writes <c>.squad-workbench.json</c> in <paramref name="directory"/>.</summary>
    public string ProjectFile(string directory, string json)
    {
        Inside(directory);
        var path = Path.Combine(directory, Core.SquadContext.ProjectFile.FileName);
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>Every fixture stays inside the tree, so no test writes outside its own folder.</summary>
    private void Inside(string directory)
    {
        if (!directory.StartsWith(Home, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{directory} is outside the test tree {Home}.");
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Home, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the system cleans its temp folder eventually.
        }
        catch (UnauthorizedAccessException)
        {
            // As above.
        }
    }
}

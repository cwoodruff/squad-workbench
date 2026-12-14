namespace Workbench.App.Services;

/// <summary>
/// Looks for the same markers as the core project detector (a <c>.squad</c> folder or
/// <c>.github/agents/squad.agent.md</c>, between the folder and its repository root). Core's detector
/// is internal, so this mirrors its marker rules; replace it when core exposes one.
/// </summary>
internal sealed class FolderProjectInspector : IProjectInspector
{
    public ProjectSummary Inspect(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
        {
            return new ProjectSummary(false, false, false);
        }

        string? root = null;
        for (var directory = Path.GetFullPath(folder); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            var git = Path.Combine(directory, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                root = directory;
                break;
            }
        }

        var top = root ?? Path.GetFullPath(folder);
        for (var directory = Path.GetFullPath(folder); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (Directory.Exists(Path.Combine(directory, ".squad"))
                || File.Exists(Path.Combine(directory, ".github", "agents", "squad.agent.md")))
            {
                return new ProjectSummary(true, true, root is not null);
            }

            if (string.Equals(directory, top, StringComparison.Ordinal))
            {
                break;
            }
        }

        return new ProjectSummary(true, false, root is not null);
    }
}

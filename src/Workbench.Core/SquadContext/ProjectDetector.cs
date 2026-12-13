using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The <see cref="IProjectDetector"/> (WB-023). See the interface for the rules, which follow the
/// M1 design review's rulings on spec 2.14.
/// </summary>
/// <remarks>
/// Warnings are returned in <see cref="AgentSelection.Warnings"/> for the caller to show and log;
/// this type does not log (structured logging, WB-021, is not on main yet).
/// </remarks>
internal sealed class ProjectDetector : IProjectDetector
{
    private const string GitMarker = ".git";
    private const string SquadDirectory = ".squad";

    private static readonly string[] SquadAgentFile = [".github", "agents", "squad.agent.md"];

    private readonly string? _homeDirectory;

    /// <summary>Creates a detector that stops at the current user's home directory.</summary>
    public ProjectDetector()
        : this(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
    {
    }

    /// <summary>Creates a detector that stops at <paramref name="homeDirectory"/>. For tests.</summary>
    /// <param name="homeDirectory">
    /// The directory never matched as an ancestor. Null, empty or missing means there is none.
    /// </param>
    internal ProjectDetector(string? homeDirectory)
    {
        _homeDirectory = string.IsNullOrEmpty(homeDirectory)
            || !Path.IsPathFullyQualified(homeDirectory)
            || !Directory.Exists(homeDirectory)
                ? null
                : RealPath.Resolve(homeDirectory);
    }

    /// <inheritdoc />
    public async Task<ProjectDetection> DetectAsync(ProjectDetectionRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrEmpty(request.ChosenFolder, nameof(request));
        if (!Path.IsPathFullyQualified(request.ChosenFolder))
        {
            // A relative folder would be resolved against the current directory (SEC-14).
            throw new ArgumentException("The chosen folder must be fully qualified.", nameof(request));
        }

        if (!Directory.Exists(request.ChosenFolder))
        {
            throw new DirectoryNotFoundException("The chosen folder does not exist.");
        }

        ct.ThrowIfCancellationRequested();

        var project = Detect(RealPath.Resolve(request.ChosenFolder));

        var warnings = new List<SelectionWarning>();
        var explicitAgent = Validated(request.Agent, SelectionWarningKind.InvalidAgentName, "agent", warnings);
        var explicitModel = Validated(request.Model, SelectionWarningKind.InvalidModelName, "model", warnings);

        var projectFile = await ProjectFile.ReadAsync(project.RepositoryRoot ?? project.WorkingDirectory, warnings, ct);

        var (agent, agentSource) =
            explicitAgent is not null ? (explicitAgent, SelectionSource.Explicit)
            : projectFile.Agent is not null ? (projectFile.Agent, SelectionSource.ProjectFile)
            : project.Kind == ProjectKind.Squad ? (AgentSelection.SquadAgent, SelectionSource.SquadDetected)
            : ((string?)null, SelectionSource.Default);

        var (model, modelSource) =
            explicitModel is not null ? (explicitModel, SelectionSource.Explicit)
            : projectFile.Model is not null ? (projectFile.Model, SelectionSource.ProjectFile)
            : ((string?)null, SelectionSource.Default);

        return new ProjectDetection(project, new AgentSelection(agent, agentSource, model, modelSource, warnings));
    }

    /// <summary>The repository root and Squad marker walk, on a real path.</summary>
    private ProjectInfo Detect(string folder)
    {
        string? repositoryRoot = null;
        for (var directory = folder; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (IsHomeAncestor(directory, folder))
            {
                break;
            }

            var git = Path.Combine(directory, GitMarker);
            if (Directory.Exists(git) || File.Exists(git))
            {
                repositoryRoot = directory;
                break;
            }
        }

        // Without a repository only the folder itself counts, so an unrelated parent never does.
        var top = repositoryRoot ?? folder;
        for (var directory = folder; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (HasSquadMarker(directory))
            {
                return new ProjectInfo(folder, repositoryRoot, ProjectKind.Squad, directory);
            }

            if (RealPath.AreSame(directory, top))
            {
                break;
            }
        }

        return new ProjectInfo(folder, repositoryRoot, ProjectKind.Plain, null);
    }

    private bool IsHomeAncestor(string directory, string folder) =>
        _homeDirectory is not null
        && !RealPath.AreSame(directory, folder)
        && RealPath.AreSame(directory, _homeDirectory);

    private static bool HasSquadMarker(string directory) =>
        Directory.Exists(Path.Combine(directory, SquadDirectory))
        || File.Exists(Path.Combine([directory, .. SquadAgentFile]));

    private static string? Validated(string? name, SelectionWarningKind kind, string what, List<SelectionWarning> warnings)
    {
        if (name is null || RuntimeNames.IsValid(name))
        {
            return name;
        }

        warnings.Add(new(kind, $"The chosen {what} name is not a valid name ({RuntimeNames.Pattern}), so it was ignored."));
        return null;
    }
}

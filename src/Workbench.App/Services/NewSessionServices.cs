namespace Workbench.App.Services;

/// <summary>Lets the user choose a folder (the system picker).</summary>
internal interface IFolderPicker
{
    /// <summary>The chosen folder's path, or null when the user cancelled or no picker is available.</summary>
    public Task<string?> PickFolderAsync();
}

/// <summary>What the New session screen learns about a folder before a session starts (spec 2.14).</summary>
/// <param name="Exists">False when the folder is missing.</param>
/// <param name="IsSquadProject">True when a Squad marker is found.</param>
/// <param name="IsGitRepository">True when the folder is inside a git repository.</param>
internal sealed record ProjectSummary(bool Exists, bool IsSquadProject, bool IsGitRepository)
{
    /// <summary>The agent the session will request: <c>squad</c> in a Squad project, otherwise none (the default).</summary>
    public string? RequestedAgent => IsSquadProject ? "squad" : null;
}

/// <summary>Detects the project kind of a folder. App-side until the core detector is public.</summary>
internal interface IProjectInspector
{
    public ProjectSummary Inspect(string folder);
}

/// <summary>The folders used recently, newest first.</summary>
internal interface IRecentFolders
{
    public IReadOnlyList<string> Load();

    /// <summary>Records <paramref name="folder"/> as the newest; keeps a bounded list without repeats.</summary>
    public void Add(string folder);
}

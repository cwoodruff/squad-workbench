namespace Workbench.App.Services;

/// <summary>Lets the user choose a folder (the system picker).</summary>
internal interface IFolderPicker
{
    /// <summary>The chosen folder's path, or null when the user cancelled or no picker is available.</summary>
    public Task<string?> PickFolderAsync();
}

/// <summary>The folders used recently, newest first.</summary>
internal interface IRecentFolders
{
    public IReadOnlyList<string> Load();

    /// <summary>Records <paramref name="folder"/> as the newest; keeps a bounded list without repeats.</summary>
    public void Add(string folder);
}

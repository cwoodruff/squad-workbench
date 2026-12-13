namespace Workbench.App.Services;

/// <summary>Opens a folder in the system file manager.</summary>
internal interface IFolderLauncher
{
    /// <summary>
    /// Asks the system to show <paramref name="directory"/>. Returns false when no window is
    /// available or the system refused.
    /// </summary>
    public Task<bool> LaunchAsync(DirectoryInfo directory);
}

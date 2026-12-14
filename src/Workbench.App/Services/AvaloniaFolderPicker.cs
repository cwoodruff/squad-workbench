using Avalonia.Platform.Storage;

namespace Workbench.App.Services;

/// <summary>Picks a folder with Avalonia's storage provider on the main window. Use it on the UI thread.</summary>
internal sealed class AvaloniaFolderPicker(MainWindowHolder window) : IFolderPicker
{
    public async Task<string?> PickFolderAsync()
    {
        var storage = window.Current?.StorageProvider;
        if (storage is null || !storage.CanPickFolder)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose the project folder",
            AllowMultiple = false,
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
}

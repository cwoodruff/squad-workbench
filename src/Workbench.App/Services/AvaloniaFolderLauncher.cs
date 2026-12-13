using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Workbench.App.Services;

/// <summary>
/// Opens folders through Avalonia's <see cref="ILauncher"/> on the main window's
/// <see cref="TopLevel"/>, with no <c>Process.Start</c> (M1 design review, G4). Use it on the UI
/// thread.
/// </summary>
internal sealed class AvaloniaFolderLauncher(MainWindowHolder window) : IFolderLauncher
{
    public Task<bool> LaunchAsync(DirectoryInfo directory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        var launcher = window.Current?.Launcher;
        return launcher is null ? Task.FromResult(false) : launcher.LaunchDirectoryInfoAsync(directory);
    }
}

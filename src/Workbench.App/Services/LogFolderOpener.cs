namespace Workbench.App.Services;

/// <summary>
/// The "Open log folder" action (M1 design review, G4). It never creates the folder: the
/// logging module owns it. Problems are shown on the <see cref="ErrorSurface"/>. Use it on the UI
/// thread. "Not set up" and "does not exist yet" are information, not errors (RAI advisory).
/// </summary>
internal sealed class LogFolderOpener(ILogFolderSource source, IFolderLauncher launcher, ErrorSurface errorSurface)
{
    internal const string NotSetUpMessage = "Logging to files is not set up yet, so there is no log folder to open.";

    public async Task OpenAsync()
    {
        var path = source.LogDirectory;
        if (string.IsNullOrWhiteSpace(path))
        {
            errorSurface.Inform(NotSetUpMessage);
            return;
        }

        var directory = new DirectoryInfo(path);
        if (!directory.Exists)
        {
            errorSurface.Inform($"The log folder does not exist yet: {directory.FullName}");
            return;
        }

        if (!await launcher.LaunchAsync(directory).ConfigureAwait(true))
        {
            errorSurface.Report($"The system did not open the log folder: {directory.FullName}");
        }
    }
}

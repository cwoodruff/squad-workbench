namespace Workbench.App.Services;

/// <summary>
/// Where the app writes its logs, for the "Open log folder" command (M1 design review, G4).
/// </summary>
/// <remarks>
/// A seam on the App side. The log location belongs to WB-021 (<c>ILogLocation</c> in
/// <c>Workbench.Core.Diagnostics</c>), which was not on main when WB-029 was written. Until it
/// is wired, <see cref="NoLogFolderSource"/> is registered and the command says logging is
/// not set up. Wiring WB-021 replaces that one registration in <c>AppHost</c> with an
/// implementation that reads <c>ILogLocation</c>.
/// </remarks>
internal interface ILogFolderSource
{
    /// <summary>The full path of the log folder, or null when logging to files is not set up.</summary>
    public string? LogDirectory { get; }
}

/// <summary>The <see cref="ILogFolderSource"/> used while no file logging is wired.</summary>
internal sealed class NoLogFolderSource : ILogFolderSource
{
    public string? LogDirectory => null;
}

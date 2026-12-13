namespace Workbench.App.Services;

/// <summary>
/// Where the app writes its logs, for the "Open log folder" command (M1 design review, G4).
/// </summary>
/// <remarks>
/// A temporary seam on the App side. The log location belongs to WB-021 (<c>ILogLocation</c> in
/// <c>Workbench.Core.Diagnostics</c>), but its registration is internal to Core and reaches the
/// App only through <c>AddWorkbenchCore</c>, which WB-030 wires into <c>AppHost</c>. Until then
/// <see cref="NoLogFolderSource"/> is registered and the command says logging is not set up.
/// WB-030 deletes this seam and <see cref="NoLogFolderSource"/> and makes
/// <see cref="LogFolderOpener"/> take <c>ILogLocation</c> directly (Ripley, PR #139 review, Q1).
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

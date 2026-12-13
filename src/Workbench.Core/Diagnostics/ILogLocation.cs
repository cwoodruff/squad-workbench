namespace Workbench.Core.Diagnostics;

/// <summary>
/// Where the log files are, so the UI can open the folder for the user. The "Open log folder"
/// command itself lives in the App shell (WB-029, M1 design review ruling G4) and opens the folder
/// with the platform launcher; Core starts no process for it.
/// </summary>
internal interface ILogLocation
{
    /// <summary>The absolute path of the log directory.</summary>
    public string Directory { get; }

    /// <summary>The absolute path of the file currently written to.</summary>
    public string ActiveFile { get; }
}

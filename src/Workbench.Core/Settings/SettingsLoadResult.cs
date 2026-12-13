namespace Workbench.Core.Settings;

/// <summary>How a load of <c>settings.json</c> ended.</summary>
internal enum SettingsLoadOutcome
{
    /// <summary>The file was read and is valid.</summary>
    Loaded,

    /// <summary>There is no file yet. The defaults are in effect.</summary>
    Missing,

    /// <summary>
    /// The file was corrupt. It was kept as <see cref="SettingsLoadResult.BackupPath"/> (null if
    /// even that failed) and the defaults are in effect.
    /// </summary>
    RecoveredFromCorrupt,

    /// <summary>The file could not be read (permissions or I/O). It was left alone and the defaults are in effect.</summary>
    Unreadable,
}

/// <summary>The settings a load put in effect and how it got them.</summary>
/// <param name="Settings">The settings now in effect.</param>
/// <param name="Outcome">How the load ended.</param>
/// <param name="BackupPath">Where a corrupt file was kept, for <see cref="SettingsLoadOutcome.RecoveredFromCorrupt"/>.</param>
/// <param name="Problem">Why the file was corrupt or unreadable.</param>
internal sealed record SettingsLoadResult(
    WorkbenchSettings Settings,
    SettingsLoadOutcome Outcome,
    string? BackupPath = null,
    string? Problem = null);

namespace Workbench.Core.Settings;

/// <summary>
/// The per-user directories the app writes to (spec 2.12). Every path is fully qualified and
/// derived from the user's profile only: no member takes or depends on a project path or the
/// current directory (SEC-08, SEC-14). The directories may not exist yet.
/// </summary>
internal interface IUserDirectories
{
    /// <summary>Holds <c>settings.json</c>.</summary>
    public string Settings { get; }

    /// <summary>Holds the rolling log files (WB-021).</summary>
    public string Logs { get; }

    /// <summary>Holds app data such as the recent folders list.</summary>
    public string Data { get; }

    /// <summary>Holds the session journals (WB-022). Always <c>&lt;Data&gt;/journal</c>.</summary>
    public string Journal { get; }
}

namespace Workbench.Core.Settings;

/// <summary>
/// Loads and saves <see cref="WorkbenchSettings"/> in <see cref="IUserDirectories.Settings"/>.
/// It has no way to name another file: no member takes a path (SEC-08, SEC-14). Consumers read
/// settings through <c>IOptionsMonitor&lt;WorkbenchSettings&gt;</c>; this store is for loading at
/// startup and for the settings screen.
/// </summary>
internal interface ISettingsStore
{
    /// <summary>The settings file, <c>&lt;Settings&gt;/settings.json</c>.</summary>
    public string FilePath { get; }

    /// <summary>
    /// The settings in effect. The first read loads the file if <see cref="LoadAsync"/> has not
    /// run yet. Never throws for a missing, unreadable or corrupt file: it falls back to
    /// <see cref="WorkbenchSettings.Defaults"/>.
    /// </summary>
    public WorkbenchSettings Current { get; }

    /// <summary>
    /// Reads the file again. A corrupt file (not JSON, an unknown property, an invalid value, an
    /// unsupported schema version, or too large) is renamed to
    /// <c>settings.json.corrupt-&lt;utc&gt;</c> and the defaults are used. Never throws for the
    /// file's content or for an I/O failure.
    /// </summary>
    public Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Validates <paramref name="settings"/> and writes it atomically (a temporary file in the
    /// same folder, then a rename), so a crash never leaves a half-written file.
    /// </summary>
    /// <exception cref="ArgumentException">The settings are not valid.</exception>
    public Task SaveAsync(WorkbenchSettings settings, CancellationToken cancellationToken);
}

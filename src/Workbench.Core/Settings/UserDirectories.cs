namespace Workbench.Core.Settings;

/// <summary>The operating system families whose directory layout spec 2.12 defines.</summary>
internal enum UserPlatform
{
    MacOS,
    Windows,

    /// <summary>Linux, and any other Unix, which follows the XDG base directory layout.</summary>
    Linux,
}

/// <summary>
/// Resolves <see cref="IUserDirectories"/> for the current user (spec 2.12). The directory names
/// live here and nowhere else.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>macOS: <c>~/Library/Application Support/dev.squadworkbench.app</c> (settings
/// and data) and <c>~/Library/Logs/dev.squadworkbench.app</c> (logs).</description></item>
/// <item><description>Windows: <c>%APPDATA%\SquadWorkbench</c> (settings),
/// <c>%LOCALAPPDATA%\SquadWorkbench</c> (data) and <c>%LOCALAPPDATA%\SquadWorkbench\Logs</c>
/// (logs).</description></item>
/// <item><description>Linux: <c>${XDG_CONFIG_HOME:-~/.config}/squad-workbench</c> (settings),
/// <c>${XDG_STATE_HOME:-~/.local/state}/squad-workbench</c> (data) and its <c>logs</c> folder.
/// An XDG variable that is empty or not an absolute path is ignored, as the XDG specification
/// requires, so a relative value can never resolve into the current (project) directory.</description></item>
/// <item><description>Everywhere: the journal is <c>&lt;Data&gt;/journal</c>.</description></item>
/// </list>
/// There is no environment-variable override. Tests use <see cref="ForRoot"/>.
/// </remarks>
internal sealed class UserDirectories : IUserDirectories
{
    /// <summary>The application directory name on macOS (a reverse-DNS bundle id).</summary>
    public const string MacOSDirectoryName = "dev.squadworkbench.app";

    /// <summary>The application directory name on Windows.</summary>
    public const string WindowsDirectoryName = "SquadWorkbench";

    /// <summary>The application directory name on Linux.</summary>
    public const string LinuxDirectoryName = "squad-workbench";

    /// <summary>The journal folder under <see cref="Data"/>.</summary>
    public const string JournalDirectoryName = "journal";

    private UserDirectories(string settings, string logs, string data)
    {
        Settings = settings;
        Logs = logs;
        Data = data;
        Journal = Path.Combine(data, JournalDirectoryName);
    }

    public string Settings { get; }

    public string Logs { get; }

    public string Data { get; }

    public string Journal { get; }

    /// <summary>The directories of the user running this process on this operating system.</summary>
    /// <exception cref="InvalidOperationException">The user's profile cannot be located.</exception>
    public static UserDirectories ForCurrentUser() =>
        Resolve(
            CurrentPlatform(),
            Environment.GetEnvironmentVariable,
            folder => Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify));

    /// <summary>
    /// Every directory under one root: <c>settings</c>, <c>logs</c> and <c>data</c>. For tests,
    /// which inject it in place of <see cref="ForCurrentUser"/>.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="root"/> is not a fully qualified path.</exception>
    public static UserDirectories ForRoot(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        if (!Path.IsPathFullyQualified(root))
        {
            throw new ArgumentException("The root must be a fully qualified path.", nameof(root));
        }

        return new(Path.Combine(root, "settings"), Path.Combine(root, "logs"), Path.Combine(root, "data"));
    }

    /// <summary>The platform this process runs on.</summary>
    public static UserPlatform CurrentPlatform() =>
        OperatingSystem.IsMacOS() ? UserPlatform.MacOS
        : OperatingSystem.IsWindows() ? UserPlatform.Windows
        : UserPlatform.Linux;

    /// <summary>
    /// Resolves the layout of <paramref name="platform"/> from the given lookups. Pure, so the
    /// rules of every platform can be tested on any machine.
    /// </summary>
    /// <exception cref="InvalidOperationException">A required folder is empty or not fully qualified.</exception>
    public static UserDirectories Resolve(
        UserPlatform platform,
        Func<string, string?> getEnvironmentVariable,
        Func<Environment.SpecialFolder, string> getFolderPath)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentNullException.ThrowIfNull(getFolderPath);

        switch (platform)
        {
            case UserPlatform.MacOS:
                {
                    var library = Path.Combine(RequiredFolder(getFolderPath, Environment.SpecialFolder.UserProfile), "Library");
                    var support = Path.Combine(library, "Application Support", MacOSDirectoryName);
                    return new(support, Path.Combine(library, "Logs", MacOSDirectoryName), support);
                }

            case UserPlatform.Windows:
                {
                    var roaming = Path.Combine(
                        RequiredFolder(getFolderPath, Environment.SpecialFolder.ApplicationData), WindowsDirectoryName);
                    var local = Path.Combine(
                        RequiredFolder(getFolderPath, Environment.SpecialFolder.LocalApplicationData), WindowsDirectoryName);
                    return new(roaming, Path.Combine(local, "Logs"), local);
                }

            case UserPlatform.Linux:
                {
                    var home = new Lazy<string>(() => RequiredFolder(getFolderPath, Environment.SpecialFolder.UserProfile));
                    var config = Path.Combine(
                        XdgDirectory(getEnvironmentVariable, "XDG_CONFIG_HOME") ?? Path.Combine(home.Value, ".config"),
                        LinuxDirectoryName);
                    var state = Path.Combine(
                        XdgDirectory(getEnvironmentVariable, "XDG_STATE_HOME") ?? Path.Combine(home.Value, ".local", "state"),
                        LinuxDirectoryName);
                    return new(config, Path.Combine(state, "logs"), state);
                }

            default:
                throw new ArgumentOutOfRangeException(nameof(platform), platform, "Unknown platform.");
        }
    }

    private static string RequiredFolder(Func<Environment.SpecialFolder, string> getFolderPath, Environment.SpecialFolder folder)
    {
        var path = getFolderPath(folder);
        if (string.IsNullOrEmpty(path) || !Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException(
                $"The user's {folder} folder could not be located, so the settings directory cannot be resolved.");
        }

        return path;
    }

    /// <summary>An XDG base directory variable, or null when it is unset, empty or relative (XDG spec).</summary>
    private static string? XdgDirectory(Func<string, string?> getEnvironmentVariable, string name)
    {
        var value = getEnvironmentVariable(name);
        return !string.IsNullOrEmpty(value) && Path.IsPathFullyQualified(value) ? value : null;
    }
}

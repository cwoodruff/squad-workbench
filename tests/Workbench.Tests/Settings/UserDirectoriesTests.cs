using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>
/// The per-user directories of spec 2.12. The rules of every platform are tested on every CI
/// runner through <see cref="UserDirectories.Resolve"/>; <see cref="CurrentUserDirectoriesMatchThisSystemsLayout"/>
/// checks the real resolution on the system the runner is (macOS, Windows and Linux in CI).
/// </summary>
public sealed class UserDirectoriesTests
{
    /// <summary>A fully qualified fake profile on this system, never created.</summary>
    private static readonly string Profile = Path.Combine(Path.GetTempPath(), "wb-profile", "user");

    private static readonly string RoamingAppData = Path.Combine(Profile, "AppData", "Roaming");
    private static readonly string LocalAppData = Path.Combine(Profile, "AppData", "Local");

    [Fact]
    public void MacOSUsesApplicationSupportAndLogs()
    {
        var directories = UserDirectories.Resolve(UserPlatform.MacOS, NoVariables, Folders);

        var support = Path.Combine(Profile, "Library", "Application Support", "dev.squadworkbench.app");
        Assert.Equal(support, directories.Settings);
        Assert.Equal(Path.Combine(Profile, "Library", "Logs", "dev.squadworkbench.app"), directories.Logs);
        Assert.Equal(support, directories.Data);
        Assert.Equal(Path.Combine(support, "journal"), directories.Journal);
    }

    [Fact]
    public void MacOSIgnoresXdgVariables()
    {
        var xdg = Variables(("XDG_CONFIG_HOME", Path.Combine(Profile, "xdg-config")), ("XDG_STATE_HOME", Path.Combine(Profile, "xdg-state")));

        Assert.Equivalent(
            UserDirectories.Resolve(UserPlatform.MacOS, NoVariables, Folders),
            UserDirectories.Resolve(UserPlatform.MacOS, xdg, Folders));
    }

    [Fact]
    public void WindowsUsesRoamingForSettingsAndLocalForLogsAndData()
    {
        var directories = UserDirectories.Resolve(UserPlatform.Windows, NoVariables, Folders);

        Assert.Equal(Path.Combine(RoamingAppData, "SquadWorkbench"), directories.Settings);
        Assert.Equal(Path.Combine(LocalAppData, "SquadWorkbench", "Logs"), directories.Logs);
        Assert.Equal(Path.Combine(LocalAppData, "SquadWorkbench"), directories.Data);
        Assert.Equal(Path.Combine(LocalAppData, "SquadWorkbench", "journal"), directories.Journal);
    }

    [Fact]
    public void LinuxFallsBackToDotConfigAndDotLocalState()
    {
        var directories = UserDirectories.Resolve(UserPlatform.Linux, NoVariables, Folders);

        var state = Path.Combine(Profile, ".local", "state", "squad-workbench");
        Assert.Equal(Path.Combine(Profile, ".config", "squad-workbench"), directories.Settings);
        Assert.Equal(Path.Combine(state, "logs"), directories.Logs);
        Assert.Equal(state, directories.Data);
        Assert.Equal(Path.Combine(state, "journal"), directories.Journal);
    }

    [Fact]
    public void LinuxHonoursAbsoluteXdgVariables()
    {
        var config = Path.Combine(Profile, "xdg-config");
        var state = Path.Combine(Profile, "xdg-state");

        var directories = UserDirectories.Resolve(
            UserPlatform.Linux, Variables(("XDG_CONFIG_HOME", config), ("XDG_STATE_HOME", state)), Folders);

        Assert.Equal(Path.Combine(config, "squad-workbench"), directories.Settings);
        Assert.Equal(Path.Combine(state, "squad-workbench", "logs"), directories.Logs);
        Assert.Equal(Path.Combine(state, "squad-workbench"), directories.Data);
    }

    /// <summary>
    /// A relative XDG value would resolve against the current directory, which may be a project.
    /// The XDG specification says to ignore it, and so does the resolver (SEC-08, SEC-14).
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("project/.config")]
    [InlineData("../elsewhere")]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void LinuxIgnoresEmptyOrRelativeXdgVariables(string value)
    {
        var directories = UserDirectories.Resolve(
            UserPlatform.Linux, Variables(("XDG_CONFIG_HOME", value), ("XDG_STATE_HOME", value)), Folders);

        Assert.Equivalent(UserDirectories.Resolve(UserPlatform.Linux, NoVariables, Folders), directories);
    }

    [Theory]
    [InlineData(nameof(UserPlatform.MacOS))]
    [InlineData(nameof(UserPlatform.Windows))]
    [InlineData(nameof(UserPlatform.Linux))]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public void AMissingProfileFolderIsAnErrorNotTheCurrentDirectory(string platformName)
    {
        var platform = Enum.Parse<UserPlatform>(platformName);
        Assert.Throws<InvalidOperationException>(() => UserDirectories.Resolve(platform, NoVariables, _ => string.Empty));
        Assert.Throws<InvalidOperationException>(() => UserDirectories.Resolve(platform, NoVariables, _ => "relative/home"));
    }

    [Fact]
    public void ForRootPutsEveryDirectoryUnderTheRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "wb-root");

        var directories = UserDirectories.ForRoot(root);

        Assert.Equal(Path.Combine(root, "settings"), directories.Settings);
        Assert.Equal(Path.Combine(root, "logs"), directories.Logs);
        Assert.Equal(Path.Combine(root, "data"), directories.Data);
        Assert.Equal(Path.Combine(root, "data", "journal"), directories.Journal);
        Assert.Throws<ArgumentException>(() => UserDirectories.ForRoot("relative"));
    }

    /// <summary>
    /// The real resolution on the system this runs on, against an expectation built
    /// independently from the OS's own profile folders. CI runs it on macOS, Windows and Linux.
    /// </summary>
    [Fact]
    public void CurrentUserDirectoriesMatchThisSystemsLayout()
    {
        var directories = UserDirectories.ForCurrentUser();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        string settings, logs, data;
        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal(UserPlatform.MacOS, UserDirectories.CurrentPlatform());
            settings = data = Path.Combine(home, "Library", "Application Support", "dev.squadworkbench.app");
            logs = Path.Combine(home, "Library", "Logs", "dev.squadworkbench.app");
        }
        else if (OperatingSystem.IsWindows())
        {
            Assert.Equal(UserPlatform.Windows, UserDirectories.CurrentPlatform());

            // Spec 2.12 and the design review name the variables: %APPDATA% and %LOCALAPPDATA%.
            settings = Path.Combine(RequiredVariable("APPDATA"), "SquadWorkbench");
            data = Path.Combine(RequiredVariable("LOCALAPPDATA"), "SquadWorkbench");
            logs = Path.Combine(data, "Logs");
        }
        else
        {
            Assert.True(OperatingSystem.IsLinux(), "CI runs only macOS, Windows and Linux.");
            Assert.Equal(UserPlatform.Linux, UserDirectories.CurrentPlatform());
            settings = Path.Combine(XdgOr("XDG_CONFIG_HOME", Path.Combine(home, ".config")), "squad-workbench");
            data = Path.Combine(XdgOr("XDG_STATE_HOME", Path.Combine(home, ".local", "state")), "squad-workbench");
            logs = Path.Combine(data, "logs");
        }

        Assert.Equal(settings, directories.Settings);
        Assert.Equal(logs, directories.Logs);
        Assert.Equal(data, directories.Data);
        Assert.Equal(Path.Combine(data, "journal"), directories.Journal);

        foreach (var path in new[] { directories.Settings, directories.Logs, directories.Data, directories.Journal })
        {
            Assert.True(Path.IsPathFullyQualified(path), $"{path} is not fully qualified");
            Assert.False(IsUnder(path, RepositoryLayout.Root), $"{path} is inside the repository");
        }
    }

    private static string? NoVariables(string name) => null;

    private static string Folders(Environment.SpecialFolder folder) => folder switch
    {
        Environment.SpecialFolder.UserProfile => Profile,
        Environment.SpecialFolder.ApplicationData => RoamingAppData,
        Environment.SpecialFolder.LocalApplicationData => LocalAppData,
        _ => throw new InvalidOperationException($"Unexpected folder {folder}"),
    };

    private static Func<string, string?> Variables(params (string Name, string Value)[] values) =>
        name => values.FirstOrDefault(value => value.Name == name).Value;

    private static string RequiredVariable(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        Assert.False(string.IsNullOrEmpty(value), $"{name} is not set");
        return value;
    }

    private static string XdgOr(string name, string fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrEmpty(value) && Path.IsPathRooted(value) ? value : fallback;
    }

    private static bool IsUnder(string path, string directory)
    {
        var relative = Path.GetRelativePath(directory, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}

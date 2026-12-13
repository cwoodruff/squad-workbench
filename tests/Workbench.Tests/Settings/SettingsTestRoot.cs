using Workbench.Core.Settings;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Settings;

/// <summary>
/// A disposable user-directory root under the temp folder, so a test never touches the real
/// profile, plus a store over it with a controlled clock.
/// </summary>
internal sealed class SettingsTestRoot : IDisposable
{
    public SettingsTestRoot()
    {
        Root = Directory.CreateTempSubdirectory("wb-settings-").FullName;
        Directories = UserDirectories.ForRoot(Root);
    }

    public string Root { get; }

    public UserDirectories Directories { get; }

    public ManualTimeProvider Time { get; } = new();

    public SettingsChangeTokenSource Changes { get; } = new();

    public string SettingsFile => Path.Combine(Directories.Settings, SettingsStore.FileName);

    public SettingsStore CreateStore() => new(Directories, Changes, Time);

    /// <summary>Writes <paramref name="content"/> as the settings file, creating its folder.</summary>
    public void WriteSettingsFile(string content)
    {
        Directory.CreateDirectory(Directories.Settings);
        File.WriteAllText(SettingsFile, content);
    }

    /// <summary>Every file in the settings folder, by name, sorted.</summary>
    public IReadOnlyList<string> SettingsFolderFiles() =>
        Directory.Exists(Directories.Settings)
            ? [.. Directory.EnumerateFileSystemEntries(Directories.Settings).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)]
            : [];

    public void Dispose()
    {
        Changes.Dispose();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the temp folder is cleaned by the system eventually.
        }
    }
}

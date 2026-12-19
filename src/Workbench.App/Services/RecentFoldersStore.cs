using System.Text.Json;
using Workbench.Core.Settings;

namespace Workbench.App.Services;

/// <summary>
/// Keeps the recent folders in <c>recent-folders.json</c> under Core's
/// <see cref="IUserDirectories.Data"/> (spec 2.12, #163), so the list lives with the app's other
/// per-user data and never in a folder the App picks for itself. A missing, damaged or oversized
/// file is an empty list.
/// </summary>
/// <remarks>
/// The list is not a setting: <see cref="WorkbenchSettings"/> holds security-relevant choices with
/// a strict schema, so the folders are not written through <see cref="ISettingsStore"/>.
/// </remarks>
internal sealed class RecentFoldersStore : IRecentFolders
{
    /// <summary>How many folders are kept.</summary>
    public const int Capacity = 10;

    /// <summary>The file name under <see cref="IUserDirectories.Data"/>.</summary>
    public const string FileName = "recent-folders.json";

    /// <summary>A larger file is not read; ten paths never come near it.</summary>
    internal const int MaxFileBytes = 64 * 1024;

    private const UnixFileMode OwnerOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode OwnerOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly Lock _gate = new();
    private readonly string _directory;

    public RecentFoldersStore(IUserDirectories directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        _directory = directories.Data;
        FilePath = Path.Combine(_directory, FileName);
    }

    /// <summary>The file the list is kept in.</summary>
    public string FilePath { get; }

    public IReadOnlyList<string> Load()
    {
        lock (_gate)
        {
            return Read();
        }
    }

    public void Add(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        lock (_gate)
        {
            var list = Read().Where(existing => !string.Equals(existing, folder, StringComparison.Ordinal)).ToList();
            list.Insert(0, folder);
            if (list.Count > Capacity)
            {
                list.RemoveRange(Capacity, list.Count - Capacity);
            }

            try
            {
                Write(JsonSerializer.SerializeToUtf8Bytes(list));
            }
            catch (IOException)
            {
                // Remembering folders is a convenience; failing to save never blocks a session.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void Write(byte[] content)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, OwnerOnlyDirectory);
        }

        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = OwnerOnlyFile;
        }

        using var stream = new FileStream(FilePath, options);
        stream.Write(content);
    }

    private List<string> Read()
    {
        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length > MaxFileBytes)
            {
                return [];
            }

            return JsonSerializer.Deserialize<List<string>>(File.ReadAllBytes(FilePath))?
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Take(Capacity)
                .ToList() ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}

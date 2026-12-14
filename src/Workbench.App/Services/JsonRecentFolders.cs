using System.Text.Json;

namespace Workbench.App.Services;

/// <summary>Keeps the recent folders in a small JSON file. A missing or damaged file is an empty list.</summary>
internal sealed class JsonRecentFolders(string path) : IRecentFolders
{
    public const int Capacity = 10;

    private readonly Lock _gate = new();

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SquadWorkbench", "recent-folders.json");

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
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(list));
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

    private List<string> Read()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path))?.Where(p => !string.IsNullOrWhiteSpace(p)).Take(Capacity).ToList() ?? []
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}

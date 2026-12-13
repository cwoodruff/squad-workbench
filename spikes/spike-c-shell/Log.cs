namespace SpikeC;

internal static class Log
{
    private static readonly object Gate = new();
    private static string? _file;

    public static void Init(string? file) => _file = file;

    public static void Write(string message)
    {
        var line = $"{DateTimeOffset.Now:HH:mm:ss.fff} [{Environment.CurrentManagedThreadId}] {message}";
        lock (Gate)
        {
            Console.WriteLine(line);
            if (_file is not null)
            {
                File.AppendAllText(_file, line + Environment.NewLine);
            }
        }
    }
}

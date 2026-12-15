using Avalonia.Threading;

namespace SpikeC;

// Polls a plain text file for new lines and runs each as a command on the UI thread.
// Commands: close, show, state idle|running|needs, count N, notify all|labs|dn-apple|un|ns|osascript, labscheck (H6 labs-only),
// status, menu <header>, quit.
internal static class Control
{
    public static void Start(string? path, Action<string> execute)
    {
        if (path is null)
        {
            return;
        }

        if (!File.Exists(path))
        {
            File.WriteAllText(path, "");
        }

        long offset = new FileInfo(path).Length;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            var length = new FileInfo(path).Length;
            if (length <= offset)
            {
                return;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            stream.Seek(offset, SeekOrigin.Begin);
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            offset = length;
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                execute(line);
            }
        };
        timer.Start();
        Log.Write($"control channel polling {path}");
    }
}

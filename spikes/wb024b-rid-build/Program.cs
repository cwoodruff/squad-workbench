using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using GitHub.Copilot;

// WB-024b spike probe (#132, #24). Offline only.
//   natives  : renders text through Avalonia headless with real Skia drawing and HarfBuzz shaping,
//              then prints which native libraries the process loaded and from where.
//   copilot  : starts a CopilotClient with Connection null, no CliPath and no COPILOT_CLI_PATH.
//              run.sh has placed a recorder script where the SDK looks, so nothing real runs.
Console.WriteLine($"BaseDirectory={AppContext.BaseDirectory}");
Console.WriteLine($"RID={RuntimeInformation.RuntimeIdentifier}");

var mode = args.Length > 0 ? args[0] : "natives";
if (mode == "natives")
{
    // Not disposed: with Avalonia 12.2.1 Dispose hangs after a dispatch (see tests/Workbench.Tests/App/HeadlessSetup.cs).
    var session = HeadlessUnitTestSession.StartNew(typeof(ProbeApp));
    var inkPixels = await session.Dispatch(() =>
    {
        var window = new Window
        {
            Width = 200,
            Height = 60,
            Background = Brushes.White,
            Content = new TextBlock { Text = "Workbench", FontSize = 24, Foreground = Brushes.Black },
        };
        window.Show();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame");
        var size = frame.PixelSize;
        var buffer = new byte[size.Width * size.Height * 4];
        unsafe
        {
            fixed (byte* p = buffer)
            {
                frame.CopyPixels(new PixelRect(size), (nint)p, buffer.Length, size.Width * 4);
            }
        }
        var ink = 0;
        for (var i = 0; i < buffer.Length; i += 4)
        {
            if (buffer[i] < 128 && buffer[i + 1] < 128 && buffer[i + 2] < 128)
            {
                ink++;
            }
        }
        return ink;
    }, CancellationToken.None);
    Console.WriteLine($"RESULT: rendered text with Skia, dark pixels={inkPixels}");
    foreach (var path in LoadedLibraries().Distinct())
    {
        if (path.Contains("Skia", StringComparison.OrdinalIgnoreCase) || path.Contains("HarfBuzz", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine($"LOADED {path}");
        }
    }
    Console.Out.Flush();
    Environment.Exit(inkPixels > 0 ? 0 : 1);
}

await using var client = new CopilotClient(new CopilotClientOptions());
using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
try
{
    await client.StartAsync(cts.Token);
    Console.WriteLine("RESULT: started (unexpected)");
}
catch (Exception ex)
{
    Console.WriteLine($"RESULT: {ex.GetType().Name}: {ex.Message}");
}
return 0;

// Paths of the native libraries mapped into this process.
static IEnumerable<string> LoadedLibraries()
{
    if (OperatingSystem.IsLinux())
    {
        return File.ReadLines("/proc/self/maps").Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(f => f.Length >= 6).Select(f => f[5]);
    }
    if (OperatingSystem.IsWindows())
    {
        return Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Select(m => m.FileName ?? "");
    }
    var psi = new ProcessStartInfo("/usr/sbin/lsof", $"-p {Environment.ProcessId} -Fn") { RedirectStandardOutput = true };
    using var lsof = Process.Start(psi)!;
    var lines = lsof.StandardOutput.ReadToEnd().Split('\n').Where(l => l.StartsWith('n')).Select(l => l[1..]).ToList();
    lsof.WaitForExit();
    return lines;
}

/// <summary>Headless app with real Skia drawing (not the headless drawing stub the tests use).</summary>
public sealed class ProbeApp : Application
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<ProbeApp>()
            .UseSkia()
            .UseHarfBuzz()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

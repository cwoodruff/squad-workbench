using Avalonia;
using Avalonia.Labs.Notifications;

namespace SpikeC;

// Throwaway Spike C app (WB-009). See docs/spikes/spike-c-shell.md.
//
// Arguments:
//   --control <file>   poll <file> for commands (one per line), see Control.cs
//   --log <file>       append the log to <file> as well as stdout
//   --accessory        macOS only: do not show a Dock icon (ShowInDock = false)
//   --no-labs          do not register Avalonia.Labs.Notifications
internal static class Program
{
    public static string[] Args { get; private set; } = [];

    [STAThread]
    private static int Main(string[] args)
    {
        Args = args;
        Log.Init(ArgValue("--log"));
        Log.Write($"start pid={Environment.ProcessId} os={Environment.OSVersion} arch={System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}");
        Log.Write($"exe={Environment.ProcessPath}");
        if (OperatingSystem.IsMacOS())
        {
            Log.Write($"mac main bundle identifier={MacInterop.MainBundleIdentifier() ?? "(none)"}");
        }

        var exit = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        Log.Write($"exit code={exit}");
        return exit;
    }

    public static string? ArgValue(string name)
    {
        var i = Array.IndexOf(Args, name);
        return i >= 0 && i + 1 < Args.Length ? Args[i + 1] : null;
    }

    public static bool HasArg(string name) => Array.IndexOf(Args, name) >= 0;

    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = !HasArg("--accessory") });

        if (!HasArg("--no-labs"))
        {
            // Attempt 1: Avalonia.Labs.Notifications. On macOS it registers a manager only when the
            // process has a main bundle identifier (that is, it runs from inside a .app bundle).
            builder = builder.WithAppNotifications(new AppNotificationOptions());
        }

        return builder;
    }
}

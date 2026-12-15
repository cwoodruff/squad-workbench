using Avalonia;
using Avalonia.Labs.Notifications;
using Workbench.App.Composition;
using Workbench.App.Platform;

namespace Workbench.App;

internal static class Program
{
    // Avalonia is not usable until Main runs: do not touch Avalonia types before AppMain is called.
    [STAThread]
    private static int Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    // Also used by the visual designer.
    public static AppBuilder BuildAvaloniaApp()
    {
        var builder = AppBuilder.Configure(() => new App(AppHost.Build(PlatformServices.Detect())))
            .UsePlatformDetect();

        // Labs registers a backend, and only inside a .app bundle (WB-043, spec 2.12). Elsewhere nothing is
        // registered, and the notification service reports unsupported with the reason.
        return OperatingSystem.IsMacOS() && MacOSBundle.IsInsideAppBundle(AppContext.BaseDirectory)
            ? builder.WithAppNotifications(new AppNotificationOptions())
            : builder;
    }
}

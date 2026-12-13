using Avalonia;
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
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure(() => new App(AppHost.Build(PlatformServices.Detect())))
            .UsePlatformDetect();
}

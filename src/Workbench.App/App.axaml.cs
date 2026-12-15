using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;

namespace Workbench.App;

/// <summary>
/// The Avalonia application. It takes the host built by <c>AppHost</c>, installs the global
/// exception handler, shows the main window, starts the host and stops it before exit.
/// </summary>
internal sealed partial class App : Application
{
    private readonly IHost _host;

    public App(IHost host) => _host = host;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var services = _host.Services;
        services.GetRequiredService<GlobalExceptionHandler>().Install();

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow { DataContext = services.GetRequiredService<MainWindowViewModel>() };
            services.GetRequiredService<MainWindowHolder>().Current = window;
            desktop.MainWindow = window;
            services.GetRequiredService<AppShell>().Desktop = desktop;

            var shutdown = services.GetRequiredService<ShutdownCoordinator>();
            // The tray keeps the app alive with no window; only Quit, a system shutdown or a signal ends it.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var quit = services.GetRequiredService<QuitFlow>();
            window.Closing += (_, e) =>
            {
                if (quit.OnWindowClosing(e.CloseReason == WindowCloseReason.WindowClosing))
                {
                    e.Cancel = true;
                }
            };
            desktop.ShutdownRequested += (_, e) =>
            {
                // Quit confirmed, a system shutdown, a sign-out or a signal: the host stop that follows
                // stops every session (the session manager is disposed with it), and the window may close.
                quit.MarkExiting();
                shutdown.OnShutdownRequested(e, () => desktop.Shutdown());
            };

            // The host's console lifetime turns SIGTERM and Ctrl+C into a host stop request. Route
            // it into the same shutdown path as Quit, or the signal is swallowed and the app keeps
            // running. A stop the coordinator started itself is already on that path.
            services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(() =>
                Dispatcher.UIThread.Post(() =>
                {
                    if (shutdown.Stopping is null)
                    {
                        desktop.TryShutdown();
                    }
                }));
        }

        _ = StartHostAsync(services);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime)
        {
            // After the window exists: the tray's Open needs it. It never throws; no tray is fine.
            services.GetRequiredService<Workbench.App.Tray.TrayController>().Start();
            // Notifications are a bonus on top of the tray (WB-043); creating it starts it following the Needs you list.
            _ = services.GetRequiredService<Workbench.Core.Notifications.NeedsYouNotifier>();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartHostAsync(IServiceProvider services)
    {
        try
        {
            await _host.StartAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogHostStartFailed(services.GetRequiredService<ILogger<App>>(), exception);
            services.GetRequiredService<ErrorSurface>().Report(services.GetRequiredService<GlobalExceptionHandler>().DescribeForUser(exception));
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "The host did not start")]
    private static partial void LogHostStartFailed(ILogger logger, Exception exception);
}

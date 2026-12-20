using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Workbench.App.Approvals;
using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.App.ViewModels;
using Workbench.Core;
using Workbench.Core.Approvals;
using Workbench.Core.Notifications;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.App.Composition;

/// <summary>
/// The composition root (spec 2.8, WB-029). Every service the app uses is registered here, and
/// nothing outside this class and <see cref="App"/> resolves services from the provider.
/// </summary>
/// <remarks>
/// Shared file (M1 design review): later issues add one line per screen or module and never
/// rewrite another issue's lines. WB-030 adds <c>AddWorkbenchCore</c> (which brings WB-021's
/// file logger and <c>ILogLocation</c>) and <c>AddCopilotRuntime</c>, and replaces the
/// <see cref="ILogFolderSource"/> seam with <c>ILogLocation</c>.
/// </remarks>
internal static class AppHost
{
    /// <summary>The application name the host reports.</summary>
    internal const string ApplicationName = "Squad Workbench";

    /// <summary>The display name of the runtime every session runs on (WB-059).</summary>
    internal const string CopilotRuntimeName = "GitHub Copilot SDK";

    /// <summary>
    /// Builds the host. The builder starts empty: no configuration sources (no environment
    /// variables, command line or appsettings.json) and no logging providers, so nothing outside
    /// the app's own settings changes its behavior. <paramref name="configure"/> runs last, for
    /// tests to replace services.
    /// </summary>
    public static IHost Build(HostOperatingSystem operatingSystem, Action<IServiceCollection>? configure = null)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = ApplicationName,
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });

        // A missing or captive registration fails at startup, not when a screen first opens.
        builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        }));

        // #135 ruling Q1: no provider other than the ones the app adds itself, and no level filter
        // in front of them. WB-021's provider filters by its own runtime log level switch, so a
        // default minimum of Information here would make Debug and Trace unreachable.
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace);

        var services = builder.Services;

        // Core services.
        services.AddSingleton(TimeProvider.System);
        services.AddWorkbenchCore();
        services.AddHostedService<CoreStartupService>();
        services.AddSingleton<INotificationSetting, StoreNotificationSetting>();

        // Operating system services (spec 2.8).
        services.AddPlatformServices(operatingSystem);

        // Shell services.
        services.AddSingleton<INavigator, Navigator>();
        services.AddSingleton<ErrorSurface>();
        services.AddSingleton<IProcessExceptionEvents, ProcessExceptionEvents>();
        services.AddSingleton<GlobalExceptionHandler>();
        services.AddSingleton<ShutdownCoordinator>();
        services.AddSingleton<MainWindowHolder>();
        services.AddSingleton<IFolderLauncher, AvaloniaFolderLauncher>();
        services.AddSingleton<ILogFolderSource, NoLogFolderSource>();
        services.AddSingleton<LogFolderOpener>();

        // Sessions (WB-030): the manager, and the one layer that moves its events to the UI thread.
        // The one approval broker (WB-035) serves every session; the manager hands it to the runtime,
        // and the Needs you screen decides through it (WB-040). No deny-after timeout is set: the
        // Settings screen does not carry the setting yet, so approvals wait until answered.
        services.AddSingleton<IUiDispatcher, AvaloniaUiDispatcher>();
        services.AddSingleton<IApprovalBroker>(provider => new ApprovalBroker(provider.GetRequiredService<TimeProvider>(), static () => null));
        // One runtime: the manager starts sessions on it, and screens read what it can do (#163:
        // the New session Model field is editable only when it can choose a model).
        services.AddSingleton<ISessionRuntime>(provider =>
            new CopilotSessionRuntime(provider.GetRequiredService<ILoggerFactory>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => provider.GetRequiredService<ISessionRuntime>().Capabilities);
        services.AddSingleton<ISessionManager>(provider => SessionManagerFactory.Create(
            provider.GetRequiredService<ISessionRuntime>(),
            new SessionManagerSettings { ApprovalBroker = provider.GetRequiredService<IApprovalBroker>() }));

        // WB-059: the Info tab names the runtime the manager runs on and shows its capabilities.
        services.AddSingleton(provider =>
            new SessionRuntimeDescription(CopilotRuntimeName, provider.GetRequiredService<ISessionRuntime>().Capabilities));
        services.AddSingleton(provider => new NeedsYouList(provider.GetRequiredService<ISessionManager>(), provider.GetRequiredService<IApprovalBroker>()));
        services.AddSingleton<NeedsYouFeed>();
        services.AddSingleton(static p => new NeedsYouNotifier(
            p.GetRequiredService<NeedsYouList>(),
            p.GetRequiredService<ISessionManager>(),
            p.GetRequiredService<INotificationService>(),
            () => p.GetRequiredService<INotificationSetting>().IsOn,
            p.GetRequiredService<ILogger<NeedsYouNotifier>>()));
        services.AddSingleton<AppShell>();
        services.AddSingleton<IAppShell>(static p => p.GetRequiredService<AppShell>());
        services.AddSingleton<Workbench.App.Tray.ITrayPresenter, Workbench.App.Tray.AvaloniaTrayPresenter>();
        services.AddSingleton<Workbench.App.Tray.TrayController>();
        services.AddSingleton<IQuitConfirmation, AvaloniaQuitConfirmation>();
        services.AddSingleton(static p => new QuitFlow(
            p.GetRequiredService<ISessionManager>(),
            p.GetRequiredService<IApprovalBroker>(),
            p.GetRequiredService<IQuitConfirmation>(),
            p.GetRequiredService<IAppShell>(),
            () => p.GetRequiredService<Workbench.App.Tray.TrayController>().IsAvailable,
            p.GetRequiredService<ErrorSurface>(),
            p.GetRequiredService<ILogger<QuitFlow>>()));
        services.AddSingleton<IQuitFlow>(static p => p.GetRequiredService<QuitFlow>());
        services.AddSingleton<SessionFeed>();
        services.AddSingleton<SessionDetailViewModelFactory>();
        // WB-056: the Squad tab reads through Core's Squad readers and health runner (AddWorkbenchCore).
        services.AddSingleton<Workbench.App.ViewModels.Squad.SquadTabViewModelFactory>();
        services.AddSingleton<NewSessionViewModelFactory>();
        services.AddSingleton<IFolderPicker, AvaloniaFolderPicker>();
        // The project detector comes from AddWorkbenchCore (#163); recent folders live under Core's
        // per-user data directory.
        services.AddSingleton<IRecentFolders, RecentFoldersStore>();

        // Screens: one line each.
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<SessionsViewModel>();
        services.AddSingleton<NeedsYouViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<DoctorViewModel>();

        configure?.Invoke(services);

        return builder.Build();
    }
}

/// <summary>Loads the settings store and binds the log level when the host starts (#189).</summary>
internal sealed class CoreStartupService(IWorkbenchCoreStartup startup) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => startup.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

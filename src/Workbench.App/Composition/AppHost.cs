using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.App.ViewModels;

namespace Workbench.App.Composition;

/// <summary>
/// The composition root (spec 2.8, WB-029). Every service the app uses is registered here, and
/// nothing outside this class and <see cref="App"/> resolves services from the provider.
/// </summary>
/// <remarks>
/// Shared file (M1 design review): later issues add one line per screen or module and never
/// rewrite another issue's lines. WB-030 adds <c>AddWorkbenchCore</c> and
/// <c>AddCopilotRuntime</c>; WB-021 replaces the <see cref="ILogFolderSource"/> line and adds
/// its file logger.
/// </remarks>
internal static class AppHost
{
    /// <summary>The application name the host reports.</summary>
    internal const string ApplicationName = "Squad Workbench";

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

        var services = builder.Services;
        services.AddLogging();

        // Core services.
        services.AddSingleton(TimeProvider.System);

        // Operating system services (spec 2.8).
        services.AddPlatformServices(operatingSystem);

        // Shell services.
        services.AddSingleton<INavigator, Navigator>();
        services.AddSingleton<ErrorSurface>();
        services.AddSingleton<GlobalExceptionHandler>();
        services.AddSingleton<ShutdownCoordinator>();
        services.AddSingleton<MainWindowHolder>();
        services.AddSingleton<IFolderLauncher, AvaloniaFolderLauncher>();
        services.AddSingleton<ILogFolderSource, NoLogFolderSource>();
        services.AddSingleton<LogFolderOpener>();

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

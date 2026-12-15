using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Workbench.Core.Notifications;

namespace Workbench.App.Platform;

/// <summary>The operating systems the app runs on (spec 2.12).</summary>
internal enum HostOperatingSystem
{
    MacOS,
    Windows,
    Linux,
}

/// <summary>The operating system the app selected its services for, available to any service.</summary>
internal sealed record HostPlatform(HostOperatingSystem OperatingSystem);

/// <summary>
/// Selects the operating system services at startup (spec 2.8: interfaces in Core,
/// implementations in App, chosen by operating system). M1 has no such service yet; the
/// notification, tray and autostart issues add theirs in the matching branch.
/// </summary>
internal static class PlatformServices
{
    /// <summary>The operating system this process runs on.</summary>
    public static HostOperatingSystem Detect() =>
        OperatingSystem.IsMacOS() ? HostOperatingSystem.MacOS
        : OperatingSystem.IsWindows() ? HostOperatingSystem.Windows
        : OperatingSystem.IsLinux() ? HostOperatingSystem.Linux
        : throw new PlatformNotSupportedException("Squad Workbench runs on macOS, Windows and Linux only.");

    /// <summary>Registers the services for <paramref name="operatingSystem"/>.</summary>
    public static IServiceCollection AddPlatformServices(this IServiceCollection services, HostOperatingSystem operatingSystem)
    {
        ArgumentNullException.ThrowIfNull(services);

        switch (operatingSystem)
        {
            case HostOperatingSystem.MacOS:
                // Labs only inside a .app bundle (WB-043); otherwise the null service with the reason.
                services.AddSingleton<INotificationService>(_ => MacOSNotificationService.Create(AppContext.BaseDirectory, static () => new LabsNotificationSink()));
                break;
            case HostOperatingSystem.Windows:
            case HostOperatingSystem.Linux:
                // Their implementations are WB-080 and WB-081; until then the service reports unsupported.
                services.AddSingleton<INotificationService>(new NullNotificationService(
                    "Notifications are not implemented on this system yet."));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(operatingSystem), operatingSystem, "Unknown operating system.");
        }

        services.TryAddSingleton<INotificationSetting, DefaultNotificationSetting>();
        services.AddSingleton(new HostPlatform(operatingSystem));
        return services;
    }
}

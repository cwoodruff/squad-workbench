using Workbench.Core.Notifications;

namespace Workbench.App.Platform;

/// <summary>
/// The macOS notification service (WB-043, spec 2.12): <c>Avalonia.Labs.Notifications</c> behind
/// <see cref="INotificationService"/>. Labs shows a notification but reports neither the user's authorization
/// status nor a denied request, so <see cref="Authorization"/> is always <see cref="NotificationAuthorization.Unknown"/>.
/// </summary>
internal sealed class MacOSNotificationService : INotificationService
{
    /// <summary>Why the service is unsupported outside a bundle.</summary>
    internal const string NoBundleReason =
        "Squad Workbench is not running from a .app bundle. macOS shows notifications only for a bundled app, so a build started with dotnet run cannot show them.";

    /// <summary>Why the service is unsupported when the platform has no backend even inside a bundle.</summary>
    internal const string PlatformCheckFailedReason =
        "The platform notification check failed: macOS did not register a notification backend for this app.";

    private readonly INativeNotificationSink _sink;

    private MacOSNotificationService(INativeNotificationSink sink) => _sink = sink;

    /// <summary>
    /// Chooses the service for this run: the Labs one inside a <c>.app</c> bundle with a registered backend, otherwise
    /// <see cref="NullNotificationService"/> with the reason. The sink factory is not called outside a bundle.
    /// </summary>
    public static INotificationService Create(string baseDirectory, Func<INativeNotificationSink> sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!MacOSBundle.IsInsideAppBundle(baseDirectory))
        {
            return new NullNotificationService(NoBundleReason);
        }

        try
        {
            var native = sink();
            return native.IsRegistered ? new MacOSNotificationService(native) : new NullNotificationService(PlatformCheckFailedReason);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new NullNotificationService(PlatformCheckFailedReason);
        }
    }

    public bool IsSupported => true;

    public string? UnsupportedReason => null;

    public NotificationAuthorization Authorization => NotificationAuthorization.Unknown;

    public Task NotifyAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        _sink.Show(notification.Key, notification.Title, notification.Body);
        return Task.CompletedTask;
    }
}

/// <summary>Detects a <c>.app</c> bundle.</summary>
internal static class MacOSBundle
{
    /// <summary>
    /// True when <paramref name="baseDirectory"/> is inside <c>Something.app/Contents/</c>, which is where the
    /// executable and its assemblies are in a bundle. A published folder or a <c>bin/</c> folder is not.
    /// </summary>
    public static bool IsInsideAppBundle(string? baseDirectory)
    {
        if (string.IsNullOrEmpty(baseDirectory))
        {
            return false;
        }

        var parts = baseDirectory.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i + 1 < parts.Length; i++)
        {
            if (parts[i].Length > ".app".Length
                && parts[i].EndsWith(".app", StringComparison.OrdinalIgnoreCase)
                && string.Equals(parts[i + 1], "Contents", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

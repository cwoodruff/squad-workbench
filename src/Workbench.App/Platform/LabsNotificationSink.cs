using Avalonia.Labs.Notifications;

namespace Workbench.App.Platform;

/// <summary>
/// What the macOS notification service needs from the platform: whether a backend is registered, and a way to
/// show one notification. A seam so the service is tested without a bundle and without the system.
/// </summary>
internal interface INativeNotificationSink
{
    /// <summary>True when the platform registered a notification backend for this process.</summary>
    public bool IsRegistered { get; }

    /// <summary>Shows one notification. Returns nothing: the backend reports neither delivery nor a denied permission.</summary>
    public void Show(string key, string title, string body);
}

/// <summary><see cref="INativeNotificationSink"/> over <c>Avalonia.Labs.Notifications</c> 12.2.0.</summary>
internal sealed class LabsNotificationSink : INativeNotificationSink
{
    // Labs registers a manager only when the process has a main bundle identifier (spike C, check H6),
    // so this is null in a `dotnet run` build.
    public bool IsRegistered => NativeNotificationManager.Current is not null;

    public void Show(string key, string title, string body)
    {
        var manager = NativeNotificationManager.Current
            ?? throw new InvalidOperationException("No notification backend is registered.");
        var notification = manager.CreateNotification(null)
            ?? throw new InvalidOperationException("The notification backend could not create a notification.");
        notification.Title = title;
        notification.Message = body;
        notification.Tag = key;
        notification.Show();
    }
}

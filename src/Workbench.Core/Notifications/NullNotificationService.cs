namespace Workbench.Core.Notifications;

/// <summary>
/// The notification service for a system with no implementation, or where the implementation found it cannot
/// work. It reports unsupported with a reason and raises nothing.
/// </summary>
public sealed class NullNotificationService : INotificationService
{
    /// <summary>Creates the service. <paramref name="reason"/> is what Settings and Doctor show.</summary>
    public NullNotificationService(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        UnsupportedReason = reason;
    }

    /// <inheritdoc />
    public bool IsSupported => false;

    /// <inheritdoc />
    public string? UnsupportedReason { get; }

    /// <inheritdoc />
    public NotificationAuthorization Authorization => NotificationAuthorization.NotApplicable;

    /// <inheritdoc />
    public Task NotifyAsync(Notification notification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Task.CompletedTask;
    }
}

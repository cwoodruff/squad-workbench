namespace Workbench.Core.Notifications;

/// <summary>What the product knows about the user's permission to show notifications.</summary>
public enum NotificationAuthorization
{
    /// <summary>
    /// The product cannot tell. The macOS backend reports this always: <c>Avalonia.Labs.Notifications</c>
    /// exposes neither the authorization status nor a denied request (spec 2.12), so the product must
    /// never present it as allowed.
    /// </summary>
    Unknown = 0,

    /// <summary>Not applicable: the service is unsupported, so no permission is involved.</summary>
    NotApplicable = 1,
}

/// <summary>One operating system notification (FR-12). Its text is already safe to show: see <see cref="NotificationText"/>.</summary>
/// <param name="Key">Identifies the item the notification is about, so a backend can tag or replace it.</param>
/// <param name="Title">The heading.</param>
/// <param name="Body">The message. Never carries command text.</param>
public sealed record Notification(string Key, string Title, string Body);

/// <summary>
/// Raises operating system notifications (spec 2.10, FR-12). A notification is a bonus signal on top of the
/// tray. Implementations never throw because notifications are unavailable: they report it here.
/// </summary>
public interface INotificationService
{
    /// <summary>True when notifications can be raised on this system in this run.</summary>
    public bool IsSupported { get; }

    /// <summary>Why <see cref="IsSupported"/> is false, in words for the user; null while supported.</summary>
    public string? UnsupportedReason { get; }

    /// <summary>What is known about the user's permission. There is no "allowed" value: no backend can read it yet.</summary>
    public NotificationAuthorization Authorization { get; }

    /// <summary>
    /// Raises <paramref name="notification"/>. Does nothing when <see cref="IsSupported"/> is false.
    /// </summary>
    public Task NotifyAsync(Notification notification, CancellationToken cancellationToken = default);
}

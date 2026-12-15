using Workbench.Core.Notifications;

namespace Workbench.App.Platform;

/// <summary>The words Settings and Doctor use for notifications (WB-043, spec 2.12): one place, so both say the same thing.</summary>
internal static class NotificationStatusText
{
    /// <summary>Said when the service is supported but the permission cannot be read.</summary>
    internal const string UnknownPermission = "Permission: unknown. Notifications may be off in System Settings > Notifications.";

    /// <summary>The status line for <paramref name="service"/> and the setting.</summary>
    public static string Describe(INotificationService service, bool settingOn)
    {
        ArgumentNullException.ThrowIfNull(service);
        if (!service.IsSupported)
        {
            return $"Notifications are unsupported: {service.UnsupportedReason}";
        }

        // No backend can read the permission yet (Labs cannot), so it is never described as allowed.
        var setting = settingOn ? "Notifications are turned on." : "Notifications are turned off.";
        return $"{setting} {UnknownPermission}";
    }
}

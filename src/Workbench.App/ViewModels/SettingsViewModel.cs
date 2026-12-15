using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.Core.Notifications;

namespace Workbench.App.ViewModels;

/// <summary>
/// The Settings page (spec 2.11, FR-27). Until the settings screen is built it shows the one thing that
/// exists: whether notifications are supported, and why not (WB-043).
/// </summary>
internal sealed class SettingsViewModel(INotificationService notifications, INotificationSetting setting)
    : PageViewModel(AppPage.Settings, "Settings", "There are no settings to change yet.")
{
    /// <summary>The notification state in words: unsupported with its reason, or on/off with an unknown permission.</summary>
    public string NotificationStatus { get; } = NotificationStatusText.Describe(notifications, setting.IsOn);
}

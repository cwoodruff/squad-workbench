using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.Core.Notifications;

namespace Workbench.App.ViewModels;

/// <summary>
/// The Doctor page (spec 2.11). The doctor checks are not built yet; it shows the notification state
/// (WB-043), unsupported with its reason, or an unknown permission and never "allowed".
/// </summary>
internal sealed class DoctorViewModel(INotificationService notifications, INotificationSetting setting)
    : PageViewModel(AppPage.Doctor, "Doctor", "No checks have run yet.")
{
    /// <summary>The notification state in words.</summary>
    public string NotificationStatus { get; } = NotificationStatusText.Describe(notifications, setting.IsOn);
}

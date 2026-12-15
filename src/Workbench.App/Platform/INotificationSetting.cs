using Workbench.Core;

namespace Workbench.App.Platform;

/// <summary>Reads the notifications setting (FR-12, FR-27) at the moment it is needed.</summary>
internal interface INotificationSetting
{
    /// <summary>True while the user wants notifications.</summary>
    public bool IsOn { get; }
}

/// <summary>
/// The setting from the real store (<c>WorkbenchSettings.Notifications</c>, through Core's
/// <see cref="IWorkbenchSettingsReader"/>), read each time. When it cannot be read the answer is off:
/// no notification is better than one the user turned off.
/// </summary>
internal sealed class StoreNotificationSetting(IWorkbenchSettingsReader reader) : INotificationSetting
{
    public bool IsOn
    {
        get
        {
            try
            {
                return reader.NotificationsEnabled;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return false;
            }
        }
    }
}

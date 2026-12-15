namespace Workbench.App.Platform;

/// <summary>Reads the notifications setting (FR-12, FR-27) at the moment it is needed.</summary>
internal interface INotificationSetting
{
    /// <summary>True while the user wants notifications.</summary>
    public bool IsOn { get; }
}

/// <summary>
/// The setting until the App can reach the settings store: always on, which is the default in
/// <c>WorkbenchSettings.Notifications</c>. Replaced when the store is wired into the composition root.
/// </summary>
internal sealed class DefaultNotificationSetting : INotificationSetting
{
    public bool IsOn => true;
}

using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>The Settings page (spec 2.11, FR-27). A placeholder until the settings screen is built.</summary>
internal sealed class SettingsViewModel()
    : PageViewModel(AppPage.Settings, "Settings", "There are no settings to change yet.");

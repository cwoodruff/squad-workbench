using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>The Sessions page (spec 2.11). A placeholder until WB-031 builds the session list.</summary>
internal sealed class SessionsViewModel()
    : PageViewModel(AppPage.Sessions, "Sessions", "No sessions yet.");

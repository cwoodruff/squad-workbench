using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>The Doctor page (spec 2.11). A placeholder until the doctor checks exist.</summary>
internal sealed class DoctorViewModel()
    : PageViewModel(AppPage.Doctor, "Doctor", "No checks have run yet.");

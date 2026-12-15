using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.Core.Approvals;

namespace Workbench.App.Approvals;

/// <summary>A session that finished its turn and waits for the user, with a jump to it (WB-040).</summary>
internal sealed partial class AwaitingInputViewModel(INavigator navigator, string prompt) : NeedsYouEntryViewModel
{
    /// <summary>What the session was asked: the first line, shortened, control characters made visible.</summary>
    public string PromptSummary { get; } = ApprovalText.MakeVisible(SessionText.PromptSummary(prompt));

    public string AccessibleName => "Session waiting for input: " + Project;

    public string OpenName => "Open session: " + Project;

    [RelayCommand]
    private void OpenSession() => navigator.ShowSessionDetail(SessionId);
}

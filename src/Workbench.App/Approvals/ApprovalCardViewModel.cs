using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.App.Approvals;

/// <summary>
/// An approval card (spec 2.11, FR-07, FR-08, SEC-10, WB-040). It shows what the agent asked for
/// in full: the literal command or target, every path and URL, the tool kind and the session. All
/// of it is text, never markup. "Allow once" and "Deny" are plain commands: neither is a default
/// button and nothing here decides on its own. One instance serves the Needs you screen and the
/// session detail, so a decision made in one place disables it in the other and the feed then
/// removes it from both.
/// </summary>
internal sealed partial class ApprovalCardViewModel : NeedsYouEntryViewModel
{
    /// <summary>Shown where the runtime sent no command or target.</summary>
    public const string NoCommandText = "Not supplied by the runtime.";

    private readonly IApprovalBroker _broker;
    private readonly Action<string> _report;

    public ApprovalCardViewModel(ApprovalRequest request, ApprovalMember? member, IApprovalBroker broker, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(report);

        _broker = broker;
        _report = report;
        Id = request.Id;
        KindText = KindName(request.Kind);
        RuntimeKind = ApprovalText.MakeVisible(request.RuntimeKind);
        Title = ApprovalText.MakeVisible(request.Title);
        HasCommand = request.CommandOrTarget is not null;

        // The one place the literal text is shaped for display: control and invisible characters
        // become visible escapes, nothing is cut or reordered.
        CommandText = request.CommandDisplay ?? NoCommandText;
        Paths = [.. request.Paths.Select(ApprovalText.MakeVisible)];
        Urls = [.. request.Urls.Select(ApprovalText.MakeVisible)];
        MemberText = MemberName(member);
        ExpiryText = request.ExpiresAt is { } expires
            ? "Denied automatically at " + expires.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) + " if nobody answers."
            : null;
        AccessibleName = "Approval request: " + Title;
        AllowName = "Allow once: " + Title;
        DenyName = "Deny: " + Title;
    }

    public ApprovalId Id { get; }

    /// <summary>The kind of permission in words, for example "Shell command".</summary>
    public string KindText { get; }

    /// <summary>The kind exactly as the runtime named it.</summary>
    public string RuntimeKind { get; }

    public string Title { get; }

    /// <summary>The literal command or target in full, or <see cref="NoCommandText"/>.</summary>
    public string CommandText { get; }

    /// <summary>False when the runtime sent no command or target.</summary>
    public bool HasCommand { get; }

    public IReadOnlyList<string> Paths { get; }

    public bool HasPaths => Paths.Count > 0;

    public IReadOnlyList<string> Urls { get; }

    public bool HasUrls => Urls.Count > 0;

    /// <summary>
    /// Who asked, worded for what is known. A member's name is whatever the model called it: it is
    /// shown as reported, never as verified (SEC-10). Updated when the attribution arrives or changes.
    /// </summary>
    [ObservableProperty]
    public partial string MemberText { get; private set; }

    /// <summary>Re-reads who asked, after the attribution arrived or changed.</summary>
    public void UpdateMember(ApprovalMember? member) => MemberText = MemberName(member);

    /// <summary>When the broker will deny it unanswered, or null.</summary>
    public string? ExpiryText { get; }

    public string AccessibleName { get; }

    public string AllowName { get; }

    public string DenyName { get; }

    /// <summary>True from the moment a decision is sent; both buttons are then disabled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AllowOnceCommand))]
    [NotifyCanExecuteChangedFor(nameof(DenyCommand))]
    public partial bool IsDecided { get; private set; }

    /// <summary>What happened to the decision, once one was sent.</summary>
    [ObservableProperty]
    public partial string? OutcomeText { get; private set; }

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private void AllowOnce() => Decide(ApprovalDecision.AllowOnce, "Allowed once");

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private void Deny() => Decide(ApprovalDecision.Deny, "Denied");

    private bool CanDecide() => !IsDecided;

    private void Decide(ApprovalDecision decision, string outcome)
    {
        if (IsDecided)
        {
            return;
        }

        bool applied;
        try
        {
            // The broker says whether this decision ended the request, so the outcome shown is the
            // one that happened, not a guess made before the call.
            applied = _broker.TryDecide(Id, decision);
        }
        catch (Exception)
        {
            // Nothing was decided: the buttons stay usable so the request can still be answered.
            OutcomeText = "Your decision could not be sent. The request is still waiting; try again.";
            _report($"Could not send the decision: {Title}");
            return;
        }

        IsDecided = true;
        OutcomeText = applied
            ? outcome
            : "Already answered, cancelled or timed out before your decision; it was not changed.";
        _report($"{(applied ? outcome : "Not changed")}: {Title}");
    }

    private static string KindName(PermissionKind kind) => kind switch
    {
        PermissionKind.Shell => "Shell command",
        PermissionKind.Url => "Web request",
        PermissionKind.Read => "Read files",
        PermissionKind.Write => "Write files",
        PermissionKind.Mcp => "MCP tool",
        PermissionKind.CustomTool => "Custom tool",
        PermissionKind.Hook => "Hook",
        PermissionKind.Memory => "Memory",
        PermissionKind.Workflow => "Workflow",
        PermissionKind.ExtensionEnvAccess => "Extension: environment access",
        PermissionKind.ExtensionManagement => "Extension: management",
        PermissionKind.ExtensionPermissionAccess => "Extension: permission access",
        _ => "Unknown kind",
    };

    private static string MemberName(ApprovalMember? member) => member switch
    {
        { Kind: ApprovalMemberKind.Coordinator } => "Coordinator (the session's own agent)",
        { IsKnown: true } => "Reported by the agent, not verified: " + ApprovalText.MakeVisible(member.Name!),
        _ => "Unknown member",
    };
}

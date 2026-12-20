using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.App.Approvals;

/// <summary>
/// An approval card (spec 2.11, FR-07, FR-08, SEC-10, WB-040). It shows what the agent asked for
/// in full: the literal command or target, every path and URL, the tool kind and the session, and for
/// <c>write</c> and <c>mcp</c> the payload under the spec 2.11 approval payload rules (#181). All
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
        _payload = request.Payload;
        Id = request.Id;
        KindText = KindName(request.Kind);
        RuntimeKind = ApprovalText.MakeVisible(request.RuntimeKind);
        Title = ApprovalText.MakeVisible(request.Title);
        HasCommand = request.CommandOrTarget is not null;
        IsDenyOnly = request.IsDenyOnly;
        HasPayloadSection = request.Kind is PermissionKind.Write or PermissionKind.Mcp;

        // The one place the literal text is shaped for display: control and invisible characters
        // become visible escapes, nothing is cut or reordered.
        CommandText = request.CommandDisplay ?? NoCommandText;
        Paths = [.. request.Paths.Select(ApprovalText.MakeVisible)];
        Urls = [.. request.Urls.Select(ApprovalText.MakeVisible)];
        MemberText = MemberName(member);
        ExpiryText = request.ExpiresAt is { } expires
            ? "Denied automatically at " + expires.ToLocalTime().ToString("t", CultureInfo.CurrentCulture) + " if nobody answers."
            : null;
        FileEditRows = [.. request.FileEdits.SelectMany(EditRows)];
        ServerDisplayName = request.ServerDisplayName is { } display ? Shortened(display) : null;
        HasSandboxBypass = request.SandboxBypassRequested;
        SandboxBypassReason = request.SandboxBypassRequested && request.SandboxBypassReason is { } reason ? Shortened(reason) : null;

        PayloadHeading = request.Payload is { } payload
            ? SourceHeading(payload.Source) + " (" + Count(payload.Length) + ")"
            : request.Kind == PermissionKind.Mcp ? "MCP arguments" : "Content to be written";
        DenyOnlyText = !IsDenyOnly ? null
            : request.Kind == PermissionKind.Mcp
                ? "The runtime did not send the arguments of this tool call, so it can only be denied."
                : "The runtime did not send the content this request writes, so it can only be denied.";
        ShowAllName = request.Payload is { IsCut: true } cut ? "Show all " + Count(cut.Length) + " of the payload" : "Show all";
        ShowPayload(PreviewOnly: true);

        // The title is the agent's words: labelled as such and never the headline (spec 2.11, #181).
        var subject = KindText + ". Agent says: " + Title;
        AccessibleName = "Approval request: " + subject;
        DenyName = "Deny: " + subject;
        _allowSubject = subject;
    }

    private readonly ApprovalPayload? _payload;
    private readonly string _allowSubject;

    // The approval whose payload "Show all" put on the card. The gate compares it with Id in the
    // allow command itself, so neither a recycled view nor an automation peer can get round it
    // (spec 2.11). This instance serves both card surfaces, Needs you and session detail.
    private ApprovalId? _wholeShownFor;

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

    /// <summary>
    /// The accessible name of "Allow once". While the button is disabled for the payload, it says why
    /// (spec 2.11).
    /// </summary>
    public string AllowName =>
        IsDenyOnly ? "Allow once is unavailable: the runtime did not send the payload, so this request can only be denied. " + _allowSubject
        : !IsWholePayloadShown ? "Allow once is unavailable until Show all has put the whole payload on the card. " + _allowSubject
        : "Allow once: " + _allowSubject;

    public string DenyName { get; }

    /// <summary>The visible reason "Allow once" is disabled for the payload, or null when it is not.</summary>
    public string? AllowBlockedText =>
        IsDecided ? null
        : IsDenyOnly ? DenyOnlyText
        : !IsWholePayloadShown ? "Allow once is available after Show all has put the whole payload on the card."
        : null;

    /// <summary>
    /// Every file edit's paths, labelled with what the edit does (spec 2.11): a move shows its source and
    /// destination. Labels are app text; paths are escaped.
    /// </summary>
    public IReadOnlyList<ApprovalPathRow> FileEditRows { get; }

    public bool HasFileEdits => FileEditRows.Count > 0;

    /// <summary><c>mcp</c>: the runtime's display name for the server, escaped and shortened, or null.</summary>
    public ApprovalShortText? ServerDisplayName { get; }

    public bool HasServerDisplayName => ServerDisplayName is not null;

    /// <summary>True for <c>write</c> and <c>mcp</c>, which have a payload section.</summary>
    public bool HasPayloadSection { get; }

    /// <summary>Names the payload's source and gives its length, or what was not sent.</summary>
    public string PayloadHeading { get; }

    /// <summary>True when the runtime sent no payload for a <c>write</c> or <c>mcp</c> request: only "Deny" is offered.</summary>
    public bool IsDenyOnly { get; }

    /// <summary>What the card says when the runtime sent no payload, or null.</summary>
    public string? DenyOnlyText { get; }

    public bool HasPayload => _payload is not null;

    /// <summary>
    /// The payload as shown: its first <see cref="ApprovalPayload.PreviewLength"/> characters, or all of
    /// it once "Show all" was chosen.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<ApprovalPayloadLine> PayloadLines { get; private set; }

    /// <summary>The cut marker while part of the payload is not shown, or null. App text.</summary>
    [ObservableProperty]
    public partial string? CutMarkerText { get; private set; }

    /// <summary>The accessible name of "Show all".</summary>
    public string ShowAllName { get; }

    /// <summary>True once the whole payload is on the card, or when there is nothing to show all of.</summary>
    public bool IsWholePayloadShown => _payload is not { IsCut: true } || _wholeShownFor == Id;

    /// <summary><c>write</c>: true when the runtime asks to write outside the sandbox.</summary>
    public bool HasSandboxBypass { get; }

    /// <summary>The app's warning line for a sandbox bypass.</summary>
    public static string SandboxBypassWarning => ApprovalText.SandboxBypassWarning;

    /// <summary>The runtime's reason for the bypass, agent text, escaped and shortened; or null when it gave none.</summary>
    public ApprovalShortText? SandboxBypassReason { get; }

    /// <summary>Shown for a bypass request whose runtime gave no reason.</summary>
    public bool HasNoSandboxBypassReason => HasSandboxBypass && SandboxBypassReason is null;

    /// <summary>True from the moment a decision is sent; both buttons are then disabled.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AllowOnceCommand))]
    [NotifyCanExecuteChangedFor(nameof(DenyCommand))]
    [NotifyCanExecuteChangedFor(nameof(ShowAllCommand))]
    [NotifyPropertyChangedFor(nameof(AllowBlockedText))]
    public partial bool IsDecided { get; private set; }

    /// <summary>What happened to the decision, once one was sent.</summary>
    [ObservableProperty]
    public partial string? OutcomeText { get; private set; }

    [RelayCommand(CanExecute = nameof(CanAllow))]
    private void AllowOnce()
    {
        // The gate is here as well as in CanExecute: Execute does not ask CanExecute, so a stale or
        // recycled button, or an automation peer, could otherwise allow what was never shown whole.
        if (!CanAllow())
        {
            return;
        }

        Decide(ApprovalDecision.AllowOnce, "Allowed once");
    }

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private void Deny() => Decide(ApprovalDecision.Deny, "Denied");

    /// <summary>Puts the whole payload on the card; "Allow once" is then offered (spec 2.11).</summary>
    [RelayCommand(CanExecute = nameof(CanShowAll))]
    private void ShowAll()
    {
        if (!CanShowAll())
        {
            return;
        }

        ShowPayload(PreviewOnly: false);
        _wholeShownFor = Id;
        OnPropertyChanged(nameof(IsWholePayloadShown));
        OnPropertyChanged(nameof(AllowName));
        OnPropertyChanged(nameof(AllowBlockedText));
        ShowAllCommand.NotifyCanExecuteChanged();
        AllowOnceCommand.NotifyCanExecuteChanged();
    }

    private bool CanDecide() => !IsDecided;

    private bool CanAllow() => !IsDecided && !IsDenyOnly && IsWholePayloadShown;

    private bool CanShowAll() => !IsDecided && !IsWholePayloadShown;

    private void ShowPayload(bool PreviewOnly)
    {
        if (_payload is null)
        {
            PayloadLines = [];
            CutMarkerText = null;
            return;
        }

        var (lines, shown) = ApprovalPayloadLines.Build(_payload, PreviewOnly ? ApprovalPayload.PreviewLength : long.MaxValue);
        PayloadLines = lines;
        CutMarkerText = shown < _payload.Length ? ApprovalText.CutMarker(_payload.Length - shown) : null;
    }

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

    private static IEnumerable<ApprovalPathRow> EditRows(ApprovalFileEdit edit, int index)
    {
        var which = "Edit " + (index + 1).ToString(CultureInfo.CurrentCulture) + ", ";
        static string Path(string? path) => ApprovalText.MakeVisible(path ?? string.Empty);
        switch (edit.Kind)
        {
            case ApprovalFileEditKind.Creation:
                yield return new ApprovalPathRow(which + "creation:", Path(edit.AfterPath));
                break;
            case ApprovalFileEditKind.Deletion:
                yield return new ApprovalPathRow(which + "deletion:", Path(edit.BeforePath));
                break;
            case ApprovalFileEditKind.Move:
                yield return new ApprovalPathRow(which + "move, source:", Path(edit.BeforePath));
                yield return new ApprovalPathRow(which + "move, destination:", Path(edit.AfterPath));
                break;
            default:
                yield return new ApprovalPathRow(which + "change:", Path(edit.AfterPath));
                break;
        }
    }

    /// <summary>Agent text shortened for display: cut before escaping, with the app's marker after it.</summary>
    private static ApprovalShortText Shortened(string text)
    {
        var (shown, hidden) = ApprovalText.Shorten(text, ApprovalPayload.PreviewLength);
        return new ApprovalShortText(shown, hidden == 0 ? null : ApprovalText.CutMarker(hidden));
    }

    private static string Count(long characters) =>
        characters == 1 ? "1 character" : characters.ToString("N0", CultureInfo.CurrentCulture) + " characters";

    private static string SourceHeading(ApprovalPayloadSource source) => source switch
    {
        ApprovalPayloadSource.Diff => "Diff from the runtime",
        ApprovalPayloadSource.NewFileContents => "New file contents",
        ApprovalPayloadSource.FileEdits => "File edits: content to be written",
        ApprovalPayloadSource.McpArguments => "MCP arguments (JSON)",
        _ => "Payload",
    };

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
        { IsKnown: true } => ApprovalText.ReportedName(member.Name!),
        _ => "Unknown member",
    };
}

/// <summary>A labelled path on the card. The label is app text; the path is escaped agent text.</summary>
internal sealed record ApprovalPathRow(string Label, string Path);

/// <summary>Agent text shortened for display: the escaped text, and the app's cut marker or null.</summary>
internal sealed record ApprovalShortText(string Shown, string? CutMarker)
{
    public bool IsCut => CutMarker is not null;
}

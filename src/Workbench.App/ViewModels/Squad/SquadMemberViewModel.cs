using CommunityToolkit.Mvvm.Input;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels.Squad;

/// <summary>
/// One roster member on the Squad tab (WB-056, FR-13). The name, role, authority and routing hints
/// come from repository files: each is cut to a cap before it is escaped, with the cut marker apart
/// (SEC-10, Bishop's #229 advisory). Opening a charter or history goes through the owner, which asks
/// the document provider by roster id.
/// </summary>
internal sealed partial class SquadMemberViewModel
{
    internal const string NoDocumentsText = "Charter and history are not available: the member's folder name is not a valid name.";

    private readonly string? _id;
    private readonly Action<SquadMemberViewModel, SquadDocumentKind> _open;

    public SquadMemberViewModel(SquadMember member, Action<SquadMemberViewModel, SquadDocumentKind> open)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(open);
        _id = member.Id;
        _open = open;
        Name = SquadText.Show(member.DisplayName, SquadText.NameLimit);
        Role = member.Role is { Length: > 0 } role ? SquadText.Show(role, SquadText.DetailLimit) : null;
        Authority = member.Authority is { Length: > 0 } authority ? SquadText.Show(authority, SquadText.DetailLimit) : null;
        RoutingHints = member.RoutingHints.Count > 0 ? SquadText.Show(string.Join(", ", member.RoutingHints), SquadText.DetailLimit) : null;
        AccessibleName = Role is null ? Name.Spoken : Name.Spoken + ", " + Role.Spoken;
    }

    /// <summary>The member's display name as written, escaped and capped.</summary>
    public ShownText Name { get; }

    /// <summary>The role, or null when the file gives none.</summary>
    public ShownText? Role { get; }

    /// <summary>The capabilities block's authority, or null.</summary>
    public ShownText? Authority { get; }

    /// <summary>The routing domains that name this member, joined, or null.</summary>
    public ShownText? RoutingHints { get; }

    /// <summary>What a screen reader says for the member's row.</summary>
    public string AccessibleName { get; }

    /// <summary>The roster id the provider accepts; null when it failed the name rule and the documents are not offered.</summary>
    internal string? Id => _id;

    /// <summary>True when the member has a valid id, so its charter and history can be asked for.</summary>
    public bool HasDocuments => _id is not null;

    /// <summary>Why the documents are not offered; null when they are.</summary>
    public string? NoDocumentsReason => HasDocuments ? null : NoDocumentsText;

    [RelayCommand(CanExecute = nameof(HasDocuments))]
    private void OpenCharter() => _open(this, SquadDocumentKind.Charter);

    [RelayCommand(CanExecute = nameof(HasDocuments))]
    private void OpenHistory() => _open(this, SquadDocumentKind.History);
}

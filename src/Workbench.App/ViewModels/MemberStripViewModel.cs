using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.App.Threading;
using Workbench.App.ViewModels.Squad;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.App.ViewModels;

/// <summary>
/// One working member in the strip (WB-058). Every text from the runtime is shown through
/// <see cref="SquadText.Show"/>: escaped and shortened, with the cut marker as separate app text
/// (SEC-10). The name is model-supplied, so it always carries <see cref="NameLabel"/>.
/// </summary>
internal sealed record MemberStripItem
{
    internal const string NoNameText = "A member the agent did not name";
    internal const string NoTaskText = "The agent did not say what it was asked to do.";

    /// <summary>The label before a reported name that matches a roster Id. Still "reported": a match proves the name is on the roster, not that this member ran.</summary>
    internal const string MatchedLabel = "Reported by the agent: ";

    /// <summary>App text shown with a matched name.</summary>
    internal const string MatchedText = "This name matches a member of the team.";

    public MemberStripItem(ActiveMember member, IReadOnlySet<string>? roster = null)
    {
        ArgumentNullException.ThrowIfNull(member);
        IsNamed = !string.IsNullOrWhiteSpace(member.MemberName);
        IsMatched = IsNamed && Matches(member.MemberName!, roster);
        NameLabel = IsMatched ? MatchedLabel : IsNamed ? ApprovalText.ReportedNameLabel : null;
        MatchNote = IsMatched ? MatchedText : null;
        Name = IsNamed ? SquadText.Show(member.MemberName!, SquadText.NameLimit) : new ShownText(NoNameText, null);
        Task = string.IsNullOrWhiteSpace(member.Task) ? new ShownText(NoTaskText, null) : SquadText.Show(member.Task, SquadText.DetailLimit);
        NameLine = (NameLabel ?? string.Empty) + Name.Text;
        AccessibleName = (NameLabel ?? string.Empty) + Name.Spoken + (IsMatched ? ". " + MatchedText : ".") + " Asked to: " + Task.Spoken;
    }

    /// <summary>True when the reported name equals a roster Id, ignoring case and nothing else.</summary>
    public bool IsMatched { get; }

    /// <summary>App text saying the name matches a team member; null when it does not.</summary>
    public string? MatchNote { get; }

    /// <summary>True when the runtime gave a name.</summary>
    public bool IsNamed { get; }

    /// <summary>
    /// "Reported by the agent: " before a name that matches a roster Id, "Reported by the agent, not
    /// verified: " before any other model-supplied name; null for an unnamed member.
    /// </summary>
    public string? NameLabel { get; }

    /// <summary>The name, escaped and shortened, or app text when there is none.</summary>
    public ShownText Name { get; }

    /// <summary>
    /// The label and the escaped name as one text, so no text on screen or read by a screen reader names
    /// the member without the label (#196). The cut marker stays separate app text.
    /// </summary>
    public string NameLine { get; }

    /// <summary>What the member was asked to do, escaped and shortened, or app text when there is none.</summary>
    public ShownText Task { get; }

    /// <summary>The screen-reader name: label, name and task, all escaped.</summary>
    public string AccessibleName { get; }

    /// <summary>
    /// The escaped accessible name. A templated item's automation name can fall back to
    /// <c>ToString</c>, and a record's default would print the raw fields (#196).
    /// </summary>
    public override string ToString() => AccessibleName;

    /// <summary>The raw reported name against the raw roster Ids, case-insensitively, before any escaping or shortening.</summary>
    private static bool Matches(string name, IReadOnlySet<string>? roster) =>
        roster is not null && roster.Any(id => string.Equals(id, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// The "who is working" strip of the session detail screen (WB-058, FR-19): the members the
/// runtime reports as dispatched and not yet finished, and what each was asked to do. It reads only
/// the session's transcript entries, never a Squad file (risk 13).
/// </summary>
/// <remarks>
/// Fail closed, so nothing misleading shows:
/// <list type="bullet">
/// <item><description>With <see cref="MemberAttribution.None"/> it never reads an entry and is never visible.</description></item>
/// <item><description>Once the session has ended nobody is shown as working, whatever the entries said.</description></item>
/// <item><description>A dispatch the tracker cannot pair (no tool call id) is not shown (<see cref="ActiveMembers"/>).</description></item>
/// <item><description>When more members are working than are tracked or shown, it says so instead of looking complete.</description></item>
/// </list>
/// </remarks>
internal sealed partial class MemberStripViewModel : ObservableObject, IDisposable
{
    /// <summary>The most members listed; the rest are counted.</summary>
    public const int MaxShown = 8;

    internal const string OverflowText = "More members are working than can be tracked, so this list is not complete.";

    private readonly ReadOnlyObservableCollection<TranscriptEntry> _entries;
    private readonly IUiDispatcher _ui;
    private readonly ActiveMembers _active = new();
    private long _applied = -1;
    private bool _ended;
    private IReadOnlySet<string>? _roster;

    public MemberStripViewModel(ReadOnlyObservableCollection<TranscriptEntry> entries, MemberAttribution attribution, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(ui);
        _entries = entries;
        _ui = ui;
        IsAvailable = attribution != MemberAttribution.None;
        if (!IsAvailable)
        {
            return;
        }

        ((INotifyCollectionChanged)entries).CollectionChanged += OnEntriesChanged;
        CatchUp();
    }

    /// <summary>False when the runtime reports no member attribution: the strip is never shown.</summary>
    public bool IsAvailable { get; }

    /// <summary>The members working now, oldest dispatch first, at most <see cref="MaxShown"/>.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MemberStripItem> Members { get; private set; } = [];

    /// <summary>Says how many more are working, or that the list is incomplete; null otherwise.</summary>
    [ObservableProperty]
    public partial string? MoreText { get; private set; }

    /// <summary>True while attribution is available, the session has not ended, and someone is working.</summary>
    [ObservableProperty]
    public partial bool IsVisible { get; private set; }

    /// <summary>
    /// The roster Ids the Squad tab read once the user opened it (WB-058). Names that equal an Id,
    /// ignoring case, are shown as matching a team member; every name stays labelled as reported.
    /// </summary>
    public void UseRoster(IReadOnlySet<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        UiThread.Assert(_ui);
        _roster = ids;
        Publish();
    }

    /// <summary>Follows the session's status: once it has ended, nobody is working.</summary>
    public void Update(SessionStatus status)
    {
        if (Sessions.SessionText.IsFinished(status))
        {
            End();
        }
    }

    /// <summary>The session has ended or is gone: nobody is shown as working from now on.</summary>
    public void End()
    {
        UiThread.Assert(_ui);
        if (!IsAvailable || _ended)
        {
            return;
        }

        _ended = true;
        _active.Clear();
        Publish();
    }

    public void Dispose()
    {
        if (IsAvailable)
        {
            ((INotifyCollectionChanged)_entries).CollectionChanged -= OnEntriesChanged;
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) => CatchUp();

    /// <summary>
    /// Applies the entries after the last one applied, in sequence order. The feed only appends
    /// newer entries, replaces streamed text in place, inserts a late older copy, or trims the
    /// oldest, so scanning back from the end to the last applied sequence finds every new entry
    /// whatever event the collection raised.
    /// </summary>
    private void CatchUp()
    {
        UiThread.Assert(_ui);
        if (_ended)
        {
            return;
        }

        var start = _entries.Count;
        while (start > 0 && _entries[start - 1].Sequence > _applied)
        {
            start--;
        }

        var changed = false;
        for (var i = start; i < _entries.Count; i++)
        {
            changed |= _active.Apply(_entries[i]);
            _applied = _entries[i].Sequence;
        }

        if (changed)
        {
            Publish();
        }
    }

    private void Publish()
    {
        var working = _active.Working;
        Members = [.. working.Take(MaxShown).Select(member => new MemberStripItem(member, _roster))];
        var hidden = working.Count - Members.Count;
        MoreText = _active.Overflowed
            ? OverflowText
            : hidden > 0 ? (hidden == 1 ? "1 more member is working." : $"{hidden} more members are working.") : null;
        IsVisible = Members.Count > 0 || MoreText is not null;
    }
}

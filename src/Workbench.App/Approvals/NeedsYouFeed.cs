using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;

namespace Workbench.App.Approvals;

/// <summary>
/// The UI's view of <see cref="NeedsYouList"/> (WB-040): the approval cards and the sessions
/// awaiting input, on the UI thread. The list raises <see cref="NeedsYouList.Changed"/> on any
/// thread; the handler here only posts one rebuild (a burst makes one), and the rebuild reconciles
/// the collections against the list. One card instance exists per approval, shared by the Needs
/// you screen and the session detail, and a card leaves both collections when the list drops it:
/// decided in either place, cancelled, expired, or its session ended. Nothing here decides.
/// </summary>
internal sealed partial class NeedsYouFeed : ObservableObject, IDisposable
{
    private readonly NeedsYouList _list;
    private readonly IApprovalBroker _broker;
    private readonly ISessionManager _manager;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;
    private readonly ObservableCollection<NeedsYouEntryViewModel> _entries = [];
    private readonly ObservableCollection<ApprovalCardViewModel> _approvals = [];
    private readonly Dictionary<ApprovalId, ApprovalCardViewModel> _cards = [];
    private readonly Dictionary<SessionId, AwaitingInputViewModel> _inputs = [];
    private int _scheduled;
    private bool _disposed;

    /// <summary>Starts following <paramref name="list"/>. Call it on the UI thread.</summary>
    public NeedsYouFeed(NeedsYouList list, IApprovalBroker broker, ISessionManager manager, INavigator navigator, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);

        _list = list;
        _broker = broker;
        _manager = manager;
        _navigator = navigator;
        _ui = ui;
        Entries = new ReadOnlyObservableCollection<NeedsYouEntryViewModel>(_entries);
        Approvals = new ReadOnlyObservableCollection<ApprovalCardViewModel>(_approvals);
        list.Changed += OnListChanged;
        Rebuild();
    }

    /// <summary>Everything that needs the user, oldest first. Changes only on the UI thread.</summary>
    public ReadOnlyObservableCollection<NeedsYouEntryViewModel> Entries { get; }

    /// <summary>The approval cards only, oldest first. The session detail filters these by session.</summary>
    public ReadOnlyObservableCollection<ApprovalCardViewModel> Approvals { get; }

    /// <summary>True while nothing needs the user.</summary>
    public bool IsEmpty => _entries.Count == 0;

    /// <summary>What the last decision did, for a live region; null before any.</summary>
    [ObservableProperty]
    public partial string? LastOutcome { get; private set; }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _list.Changed -= OnListChanged;
    }

    private void OnListChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _scheduled, 1) == 0)
        {
            _ui.Post(() =>
            {
                Interlocked.Exchange(ref _scheduled, 0);
                Rebuild();
            });
        }
    }

    private void Rebuild()
    {
        UiThread.Assert(_ui);
        if (_disposed)
        {
            return;
        }

        var items = _list.Items;
        var next = new List<NeedsYouEntryViewModel>(items.Count);
        var keepCards = new HashSet<ApprovalId>();
        var keepInputs = new HashSet<SessionId>();
        foreach (var item in items)
        {
            if (item.Kind == NeedsYouKind.Approval && item.Approval is { } request)
            {
                keepCards.Add(request.Id);
                if (!_cards.TryGetValue(request.Id, out var card))
                {
                    var (project, path) = ProjectOf(item.SessionId);
                    card = new ApprovalCardViewModel(request, item.Member, _broker, outcome => LastOutcome = outcome)
                    {
                        SessionId = item.SessionId,
                        Project = project,
                        ProjectPath = path,
                        Since = item.Since,
                    };
                    _cards.Add(request.Id, card);
                }
                else
                {
                    card.UpdateMember(item.Member);
                }

                next.Add(card);
            }
            else if (item.Kind == NeedsYouKind.Input)
            {
                keepInputs.Add(item.SessionId);
                if (!_inputs.TryGetValue(item.SessionId, out var input))
                {
                    var (project, path) = ProjectOf(item.SessionId);
                    input = new AwaitingInputViewModel(_navigator, _manager.Find(item.SessionId)?.Prompt ?? "")
                    {
                        SessionId = item.SessionId,
                        Project = project,
                        ProjectPath = path,
                        Since = item.Since,
                    };
                    _inputs.Add(item.SessionId, input);
                }

                next.Add(input);
            }
        }

        foreach (var id in _cards.Keys.Where(id => !keepCards.Contains(id)).ToList())
        {
            _cards.Remove(id);
        }

        foreach (var id in _inputs.Keys.Where(id => !keepInputs.Contains(id)).ToList())
        {
            _inputs.Remove(id);
        }

        Reconcile(_entries, next);
        Reconcile(_approvals, [.. next.OfType<ApprovalCardViewModel>()]);
        OnPropertyChanged(nameof(IsEmpty));
    }

    private (string Project, string Path) ProjectOf(SessionId id)
    {
        var directory = _manager.Find(id)?.WorkingDirectory;
        return directory is null
            ? ("Unknown project", "")
            : (ApprovalText.MakeVisible(SessionText.Project(directory)), ApprovalText.MakeVisible(directory));
    }

    /// <summary>Makes <paramref name="target"/> equal <paramref name="wanted"/> with the fewest collection events.</summary>
    private static void Reconcile<T>(ObservableCollection<T> target, List<T> wanted)
        where T : class
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            if (i < target.Count && ReferenceEquals(target[i], wanted[i]))
            {
                continue;
            }

            var existing = target.IndexOf(wanted[i]);
            if (existing >= 0)
            {
                target.Move(existing, i);
            }
            else
            {
                target.Insert(i, wanted[i]);
            }
        }
    }
}

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.Core.Sessions;

namespace Workbench.App.ViewModels;

/// <summary>
/// The Sessions page (spec 2.11, FR-03, WB-031): every session in three groups (needs you, running,
/// finished), one row each, updated as <see cref="SessionFeed"/> applies changes. Opening a row
/// shows the session detail through <see cref="INavigator"/>.
/// </summary>
internal sealed partial class SessionsViewModel : PageViewModel, IDisposable
{
    private static readonly TimeSpan ElapsedInterval = TimeSpan.FromSeconds(1);

    private readonly SessionFeed _feed;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private readonly Dictionary<SessionId, SessionRowViewModel> _rows = [];
    private bool _ticking;
    private bool _disposed;

    public SessionsViewModel(SessionFeed feed, INavigator navigator, IUiDispatcher ui, TimeProvider time)
        : base(
            AppPage.Sessions,
            "Sessions",
            "No sessions yet. Choose New session to start one in a project folder; it appears here, grouped as needs you, running and finished.")
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(time);

        _feed = feed;
        _navigator = navigator;
        _ui = ui;
        _time = time;
        _timer = time.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        NeedsYou = new ObservableCollection<SessionRowViewModel>();
        Running = new ObservableCollection<SessionRowViewModel>();
        Finished = new ObservableCollection<SessionRowViewModel>();

        ((INotifyCollectionChanged)feed.Sessions).CollectionChanged += OnSessionsChanged;
        Synchronize();
    }

    /// <summary>Sessions waiting for the user, longest waiting first.</summary>
    public ObservableCollection<SessionRowViewModel> NeedsYou { get; }

    /// <summary>Sessions that are working, newest first.</summary>
    public ObservableCollection<SessionRowViewModel> Running { get; }

    /// <summary>Sessions that have ended, most recently ended first.</summary>
    public ObservableCollection<SessionRowViewModel> Finished { get; }

    /// <summary>True when there are no sessions at all, so the page shows <see cref="PageViewModel.EmptyText"/>.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    [ObservableProperty]
    public partial bool HasNeedsYou { get; private set; }

    [ObservableProperty]
    public partial bool HasRunning { get; private set; }

    [ObservableProperty]
    public partial bool HasFinished { get; private set; }

    [ObservableProperty]
    public partial string NeedsYouHeading { get; private set; } = "Needs you";

    [ObservableProperty]
    public partial string RunningHeading { get; private set; } = "Running";

    [ObservableProperty]
    public partial string FinishedHeading { get; private set; } = "Finished";

    [RelayCommand]
    private void NewSession() => _navigator.ShowNewSession();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ((INotifyCollectionChanged)_feed.Sessions).CollectionChanged -= OnSessionsChanged;
        _timer.Dispose();
    }

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Synchronize();

    /// <summary>Brings the rows and groups in line with the feed. Sessions are few, so this is a plain diff.</summary>
    private void Synchronize()
    {
        UiThread.Assert(_ui);
        var now = _time.GetUtcNow();

        var present = new HashSet<SessionId>();
        foreach (var info in _feed.Sessions)
        {
            present.Add(info.Id);
            if (_rows.TryGetValue(info.Id, out var row))
            {
                if (!ReferenceEquals(row.Info, info))
                {
                    row.Update(info, now);
                }
            }
            else
            {
                _rows[info.Id] = new SessionRowViewModel(info, now, _navigator.ShowSessionDetail);
            }
        }

        foreach (var gone in _rows.Keys.Where(id => !present.Contains(id)).ToList())
        {
            _rows.Remove(gone);
        }

        Reconcile(NeedsYou, Ordered(SessionGroup.NeedsYou, row => row.Info.LastActivityAt, descending: false));
        Reconcile(Running, Ordered(SessionGroup.Running, row => row.Info.CreatedAt, descending: true));
        Reconcile(Finished, Ordered(SessionGroup.Finished, row => row.Info.EndedAt ?? row.Info.LastActivityAt, descending: true));

        HasNeedsYou = NeedsYou.Count > 0;
        HasRunning = Running.Count > 0;
        HasFinished = Finished.Count > 0;
        IsEmpty = _rows.Count == 0;
        NeedsYouHeading = $"Needs you ({NeedsYou.Count})";
        RunningHeading = $"Running ({Running.Count})";
        FinishedHeading = $"Finished ({Finished.Count})";

        SetTicking(Running.Count + NeedsYou.Count > 0);
    }

    private List<SessionRowViewModel> Ordered(SessionGroup group, Func<SessionRowViewModel, DateTimeOffset> key, bool descending)
    {
        var rows = _rows.Values.Where(row => row.Group == group);
        return [.. (descending ? rows.OrderByDescending(key) : rows.OrderBy(key)).ThenBy(row => row.Id.Value)];
    }

    /// <summary>Makes <paramref name="target"/> equal <paramref name="desired"/> with the fewest changes.</summary>
    private static void Reconcile(ObservableCollection<SessionRowViewModel> target, List<SessionRowViewModel> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && ReferenceEquals(target[i], desired[i]))
            {
                continue;
            }

            var found = -1;
            for (var j = i + 1; j < target.Count; j++)
            {
                if (ReferenceEquals(target[j], desired[i]))
                {
                    found = j;
                    break;
                }
            }

            if (found >= 0)
            {
                target.Move(found, i);
            }
            else
            {
                target.Insert(i, desired[i]);
            }
        }

        while (target.Count > desired.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private void SetTicking(bool wanted)
    {
        if (wanted == _ticking)
        {
            return;
        }

        _ticking = wanted;
        _timer.Change(wanted ? ElapsedInterval : Timeout.InfiniteTimeSpan, wanted ? ElapsedInterval : Timeout.InfiniteTimeSpan);
    }

    // Timer thread.
    private void OnTimer(object? state) => _ui.Post(Tick);

    private void Tick()
    {
        UiThread.Assert(_ui);
        if (_disposed)
        {
            return;
        }

        var now = _time.GetUtcNow();
        foreach (var row in _rows.Values)
        {
            row.Tick(now);
        }
    }
}

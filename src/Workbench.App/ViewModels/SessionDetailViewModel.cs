using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Approvals;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.App.ViewModels.Squad;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels;

/// <summary>
/// The session detail screen (spec 2.11, FR-04, FR-05, WB-033): the header, the live transcript,
/// the strip of team members working now (WB-058), the Squad tab (WB-056), the Info tab (WB-059) and
/// Stop with confirmation.
/// </summary>
internal sealed partial class SessionDetailViewModel : ObservableObject, IDisposable
{
    private readonly SessionFeed _feed;
    private readonly ISessionManager _manager;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;
    private readonly NeedsYouFeed _needsYou;
    private readonly ObservableCollection<ApprovalCardViewModel> _approvals = [];
    private readonly TranscriptFeed _transcript;
    private readonly CancellationTokenSource _cancellation = new();

    public SessionDetailViewModel(SessionId id, SessionFeed feed, ISessionManager manager, INavigator navigator, IUiDispatcher ui, NeedsYouFeed needsYou, InfoTabViewModel info, SquadTabViewModel squad, MemberAttribution memberAttribution = MemberAttribution.None)
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(needsYou);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(squad);

        Id = id;
        _feed = feed;
        _manager = manager;
        _navigator = navigator;
        _ui = ui;
        _needsYou = needsYou;
        Info = info;
        Squad = squad;
        Approvals = new ReadOnlyObservableCollection<ApprovalCardViewModel>(_approvals);
        ((INotifyCollectionChanged)needsYou.Approvals).CollectionChanged += OnApprovalsChanged;
        SyncApprovals();
        _transcript = feed.OpenTranscript(id);
        Strip = new MemberStripViewModel(_transcript.Entries, memberAttribution, ui);
        squad.RosterChanged += OnRosterChanged;
        ((INotifyCollectionChanged)feed.Sessions).CollectionChanged += OnSessionsChanged;
        Refresh();
    }

    public SessionId Id { get; }

    /// <summary>The entries, oldest first. Plain text: nothing in an entry is ever read as markup.</summary>
    public ReadOnlyObservableCollection<TranscriptEntry> Entries => _transcript.Entries;

    /// <summary>This session's pending approvals, oldest first, shown above the transcript (WB-040). The same cards as the Needs you screen.</summary>
    public ReadOnlyObservableCollection<ApprovalCardViewModel> Approvals { get; }

    /// <summary>True while at least one approval is pending for this session.</summary>
    public bool HasApprovals => _approvals.Count > 0;

    /// <summary>
    /// The team members the runtime reports as working, and what each was asked to do (WB-058). Built
    /// from the transcript alone; hidden when the runtime reports no member attribution.
    /// </summary>
    public MemberStripViewModel Strip { get; }

    /// <summary>The Squad tab: the team next to the session (WB-056). Hidden unless the folder is in a Squad project.</summary>
    public SquadTabViewModel Squad { get; }

    /// <summary>The Info tab: where the session runs and as what (WB-059).</summary>
    public InfoTabViewModel Info { get; }

    [ObservableProperty]
    public partial string Heading { get; private set; } = "Session";

    [ObservableProperty]
    public partial string Prompt { get; private set; } = "";

    /// <summary>Says so when the requested agent was not offered and the default was used (FR-02); null otherwise.</summary>
    [ObservableProperty]
    public partial string? FallbackNotice { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>How the session ended, once it has.</summary>
    [ObservableProperty]
    public partial string? FinalText { get; private set; }

    /// <summary>True while the user is at the end of the transcript and new entries scroll into view.</summary>
    [ObservableProperty]
    public partial bool IsFollowingTail { get; set; } = true;

    /// <summary>True while the session can still be stopped.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool CanStop { get; private set; }

    /// <summary>True while the screen asks whether to stop.</summary>
    [ObservableProperty]
    public partial bool IsConfirmingStop { get; private set; }

    [ObservableProperty]
    public partial string? StopError { get; private set; }

    public void Dispose()
    {
        ((INotifyCollectionChanged)_feed.Sessions).CollectionChanged -= OnSessionsChanged;
        ((INotifyCollectionChanged)_needsYou.Approvals).CollectionChanged -= OnApprovalsChanged;
        Squad.RosterChanged -= OnRosterChanged;
        Strip.Dispose();
        _transcript.Dispose();
        Squad.Dispose();
        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    [RelayCommand]
    private void Back() => _navigator.Show(AppPage.Sessions);

    [RelayCommand]
    private void FollowTail() => IsFollowingTail = true;

    /// <summary>Asks for confirmation; nothing stops until <see cref="ConfirmStopCommand"/>.</summary>
    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        StopError = null;
        IsConfirmingStop = true;
    }

    [RelayCommand]
    private void KeepRunning() => IsConfirmingStop = false;

    [RelayCommand]
    private async Task ConfirmStopAsync()
    {
        IsConfirmingStop = false;
        try
        {
            await _manager.StopAsync(Id, _cancellation.Token);
        }
        catch (KeyNotFoundException)
        {
            StopError = "This session is no longer running.";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException)
        {
            StopError = "The session could not be stopped: " + exception.Message;
        }
    }

    /// <summary>The roster the Squad tab read once it was opened; only passed on to the strip (WB-058).</summary>
    private void OnRosterChanged(IReadOnlySet<string> ids) => Strip.UseRoster(ids);

    private void OnApprovalsChanged(object? sender, NotifyCollectionChangedEventArgs e) => SyncApprovals();

    private void SyncApprovals()
    {
        var mine = _needsYou.Approvals.Where(card => card.SessionId == Id).ToList();
        for (var i = _approvals.Count - 1; i >= 0; i--)
        {
            if (!mine.Contains(_approvals[i]))
            {
                _approvals.RemoveAt(i);
            }
        }

        for (var i = 0; i < mine.Count; i++)
        {
            if (i < _approvals.Count && ReferenceEquals(_approvals[i], mine[i]))
            {
                continue;
            }

            var existing = _approvals.IndexOf(mine[i]);
            if (existing >= 0)
            {
                _approvals.Move(existing, i);
            }
            else
            {
                _approvals.Insert(i, mine[i]);
            }
        }

        OnPropertyChanged(nameof(HasApprovals));
    }

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        UiThread.Assert(_ui);
        var info = _feed.Sessions.FirstOrDefault(session => session.Id == Id);
        if (info is null)
        {
            Strip.End();
            Heading = "Session not found";
            StatusText = "This session is no longer in the list.";
            CanStop = false;
            IsConfirmingStop = false;
            return;
        }

        Info.Update(info);
        Squad.Update(info);
        Strip.Update(info.Status);
        Heading = SessionText.Project(info.WorkingDirectory);
        Prompt = info.Prompt;
        StatusText = SessionText.Status(info.Status);
        FinalText = SessionText.IsFinished(info.Status) ? SessionText.Final(info) : null;
        FallbackNotice = info.Agent is { FellBack: true } agent
            ? $"The '{agent.Requested}' agent was not available, so {(agent.Effective is null ? "the default agent" : $"the '{agent.Effective}' agent")} is being used."
            : null;
        CanStop = !SessionText.IsFinished(info.Status) && info.Status != SessionStatus.Stopping;
        if (!CanStop)
        {
            IsConfirmingStop = false;
        }
    }
}

/// <summary>Creates the detail view model for a session; the main window disposes it when the screen closes.</summary>
internal sealed class SessionDetailViewModelFactory(
    SessionFeed feed,
    ISessionManager manager,
    INavigator navigator,
    IUiDispatcher ui,
    NeedsYouFeed needsYou,
    IGitContextReader git,
    SessionRuntimeDescription runtime,
    IFolderLauncher launcher,
    ErrorSurface errors,
    SquadTabViewModelFactory squad)
{
    public SessionDetailViewModel Create(SessionId id) =>
        new(id, feed, manager, navigator, ui, needsYou, new InfoTabViewModel(git, runtime, launcher, errors, ui), squad.Create(), runtime.Capabilities.MemberAttribution);
}

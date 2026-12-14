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
/// The session detail screen (spec 2.11, FR-04, FR-05, WB-033): the header, the live transcript,
/// the Squad and Info tabs (empty for now) and Stop with confirmation.
/// </summary>
internal sealed partial class SessionDetailViewModel : ObservableObject, IDisposable
{
    private readonly SessionFeed _feed;
    private readonly ISessionManager _manager;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;
    private readonly TranscriptFeed _transcript;
    private readonly CancellationTokenSource _cancellation = new();

    public SessionDetailViewModel(SessionId id, SessionFeed feed, ISessionManager manager, INavigator navigator, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);

        Id = id;
        _feed = feed;
        _manager = manager;
        _navigator = navigator;
        _ui = ui;
        _transcript = feed.OpenTranscript(id);
        ((INotifyCollectionChanged)feed.Sessions).CollectionChanged += OnSessionsChanged;
        Refresh();
    }

    public SessionId Id { get; }

    /// <summary>The entries, oldest first. Plain text: nothing in an entry is ever read as markup.</summary>
    public ReadOnlyObservableCollection<TranscriptEntry> Entries => _transcript.Entries;

    public string SquadTabText { get; } = "The Squad view, with the team and who is working, arrives in a later release.";

    public string InfoTabText { get; } = "Session details arrive in a later release.";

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
        _transcript.Dispose();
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

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        UiThread.Assert(_ui);
        var info = _feed.Sessions.FirstOrDefault(session => session.Id == Id);
        if (info is null)
        {
            Heading = "Session not found";
            StatusText = "This session is no longer in the list.";
            CanStop = false;
            IsConfirmingStop = false;
            return;
        }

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
internal sealed class SessionDetailViewModelFactory(SessionFeed feed, ISessionManager manager, INavigator navigator, IUiDispatcher ui)
{
    public SessionDetailViewModel Create(SessionId id) => new(id, feed, manager, navigator, ui);
}

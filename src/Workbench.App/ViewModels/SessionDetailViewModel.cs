using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.Core.Sessions;

namespace Workbench.App.ViewModels;

/// <summary>
/// The session detail screen (spec 2.11). WB-031 opens it and shows the header; WB-033 adds the
/// live transcript, the Squad and Info tabs and the Stop button.
/// </summary>
internal sealed partial class SessionDetailViewModel : ObservableObject, IDisposable
{
    private readonly SessionFeed _feed;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;

    public SessionDetailViewModel(SessionId id, SessionFeed feed, INavigator navigator, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(feed);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);

        Id = id;
        _feed = feed;
        _navigator = navigator;
        _ui = ui;
        ((INotifyCollectionChanged)feed.Sessions).CollectionChanged += OnSessionsChanged;
        Refresh();
    }

    public SessionId Id { get; }

    [ObservableProperty]
    public partial string Heading { get; private set; } = "Session";

    [ObservableProperty]
    public partial string Prompt { get; private set; } = "";

    /// <summary>Says so when the requested agent was not offered and the default was used (FR-02); null otherwise.</summary>
    [ObservableProperty]
    public partial string? FallbackNotice { get; private set; }

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    public void Dispose() => ((INotifyCollectionChanged)_feed.Sessions).CollectionChanged -= OnSessionsChanged;

    [RelayCommand]
    private void Back() => _navigator.Show(AppPage.Sessions);

    private void OnSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        UiThread.Assert(_ui);
        var info = _feed.Sessions.FirstOrDefault(session => session.Id == Id);
        if (info is null)
        {
            Heading = "Session not found";
            StatusText = "This session is no longer in the list.";
            return;
        }

        Heading = SessionText.Project(info.WorkingDirectory);
        Prompt = info.Prompt;
        StatusText = SessionText.Status(info.Status);
        FallbackNotice = info.Agent is { FellBack: true } agent
            ? $"The '{agent.Requested}' agent was not available, so {(agent.Effective is null ? "the default agent" : $"the '{agent.Effective}' agent")} is being used."
            : null;
    }
}

/// <summary>Creates the detail view model for a session; the main window disposes it when the screen closes.</summary>
internal sealed class SessionDetailViewModelFactory(SessionFeed feed, INavigator navigator, IUiDispatcher ui)
{
    public SessionDetailViewModel Create(SessionId id) => new(id, feed, navigator, ui);
}

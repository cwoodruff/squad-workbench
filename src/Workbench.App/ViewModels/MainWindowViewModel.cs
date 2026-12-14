using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;

namespace Workbench.App.ViewModels;

/// <summary>
/// The main window: the page list, the page shown, the error banner and the
/// "Open log folder" command. The selected page follows <see cref="INavigator"/> both ways.
/// </summary>
internal sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly INavigator _navigator;
    private readonly LogFolderOpener _logFolderOpener;
    private readonly SessionDetailViewModelFactory _detailFactory;
    private readonly NewSessionViewModelFactory _newSessionFactory;
    private SessionDetailViewModel? _detail;
    private NewSessionViewModel? _newSession;

    public MainWindowViewModel(
        INavigator navigator,
        ErrorSurface errorSurface,
        LogFolderOpener logFolderOpener,
        SessionDetailViewModelFactory detailFactory,
        NewSessionViewModelFactory newSessionFactory,
        SessionsViewModel sessions,
        NeedsYouViewModel needsYou,
        SettingsViewModel settings,
        DoctorViewModel doctor)
    {
        _navigator = navigator;
        _logFolderOpener = logFolderOpener;
        _detailFactory = detailFactory;
        _newSessionFactory = newSessionFactory;
        ErrorSurface = errorSurface;
        Pages = [sessions, needsYou, settings, doctor];
        SelectedPage = PageFor(navigator.Current);
        _navigator.CurrentChanged += OnNavigatorChanged;
        OnNavigatorChanged(this, EventArgs.Empty);
    }

    /// <summary>The pages in navigation order (spec 2.11).</summary>
    public IReadOnlyList<PageViewModel> Pages { get; }

    public ErrorSurface ErrorSurface { get; }

    /// <summary>The page shown. Never null: clearing the selection keeps the current page.</summary>
    [ObservableProperty]
    public partial PageViewModel? SelectedPage { get; set; }

    /// <summary>What the window shows: the open session detail if there is one, otherwise <see cref="SelectedPage"/>.</summary>
    [ObservableProperty]
    public partial object? Content { get; private set; }

    public void Dispose()
    {
        _navigator.CurrentChanged -= OnNavigatorChanged;
        _detail?.Dispose();
        _newSession?.Dispose();
    }

    [RelayCommand]
    private Task OpenLogFolderAsync() => _logFolderOpener.OpenAsync();

    partial void OnSelectedPageChanged(PageViewModel? value)
    {
        if (value is null)
        {
            SelectedPage = PageFor(_navigator.Current);
            return;
        }

        // The navigator already shows this page (and perhaps a session detail over it): leave it.
        if (value.Page != _navigator.Current)
        {
            _navigator.Show(value.Page);
        }
    }

    private void OnNavigatorChanged(object? sender, EventArgs e)
    {
        SelectedPage = PageFor(_navigator.Current);

        var previousDetail = _detail;
        var previousNew = _newSession;
        if (_navigator.IsNewSession)
        {
            _detail = null;
            _newSession = previousNew ?? _newSessionFactory.Create();
            Content = _newSession;
        }
        else if (_navigator.CurrentSession is { } id)
        {
            _newSession = null;
            _detail = previousDetail is not null && previousDetail.Id == id ? previousDetail : _detailFactory.Create(id);
            Content = _detail;
        }
        else
        {
            _detail = null;
            _newSession = null;
            Content = SelectedPage;
        }

        if (!ReferenceEquals(previousDetail, _detail))
        {
            previousDetail?.Dispose();
        }

        if (!ReferenceEquals(previousNew, _newSession))
        {
            previousNew?.Dispose();
        }
    }

    private PageViewModel PageFor(AppPage page) => Pages.Single(candidate => candidate.Page == page);
}

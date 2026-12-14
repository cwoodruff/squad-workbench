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
    private SessionDetailViewModel? _detail;

    public MainWindowViewModel(
        INavigator navigator,
        ErrorSurface errorSurface,
        LogFolderOpener logFolderOpener,
        SessionDetailViewModelFactory detailFactory,
        SessionsViewModel sessions,
        NeedsYouViewModel needsYou,
        SettingsViewModel settings,
        DoctorViewModel doctor)
    {
        _navigator = navigator;
        _logFolderOpener = logFolderOpener;
        _detailFactory = detailFactory;
        ErrorSurface = errorSurface;
        Pages = [sessions, needsYou, settings, doctor];
        SelectedPage = PageFor(navigator.Current);
        Content = SelectedPage;
        _navigator.CurrentChanged += OnNavigatorChanged;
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

        var previous = _detail;
        if (_navigator.CurrentSession is { } id)
        {
            if (previous is null || previous.Id != id)
            {
                _detail = _detailFactory.Create(id);
                Content = _detail;
                previous?.Dispose();
            }
        }
        else
        {
            _detail = null;
            Content = SelectedPage;
            previous?.Dispose();
        }
    }

    private PageViewModel PageFor(AppPage page) => Pages.Single(candidate => candidate.Page == page);
}

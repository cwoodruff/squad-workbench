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

    public MainWindowViewModel(
        INavigator navigator,
        ErrorSurface errorSurface,
        LogFolderOpener logFolderOpener,
        SessionsViewModel sessions,
        NeedsYouViewModel needsYou,
        SettingsViewModel settings,
        DoctorViewModel doctor)
    {
        _navigator = navigator;
        _logFolderOpener = logFolderOpener;
        ErrorSurface = errorSurface;
        Pages = [sessions, needsYou, settings, doctor];
        SelectedPage = PageFor(navigator.Current);
        _navigator.CurrentChanged += OnNavigatorChanged;
    }

    /// <summary>The pages in navigation order (spec 2.11).</summary>
    public IReadOnlyList<PageViewModel> Pages { get; }

    public ErrorSurface ErrorSurface { get; }

    /// <summary>The page shown. Never null: clearing the selection keeps the current page.</summary>
    [ObservableProperty]
    public partial PageViewModel? SelectedPage { get; set; }

    public void Dispose() => _navigator.CurrentChanged -= OnNavigatorChanged;

    [RelayCommand]
    private Task OpenLogFolderAsync() => _logFolderOpener.OpenAsync();

    partial void OnSelectedPageChanged(PageViewModel? value)
    {
        if (value is null)
        {
            SelectedPage = PageFor(_navigator.Current);
            return;
        }

        _navigator.Show(value.Page);
    }

    private void OnNavigatorChanged(object? sender, EventArgs e) => SelectedPage = PageFor(_navigator.Current);

    private PageViewModel PageFor(AppPage page) => Pages.Single(candidate => candidate.Page == page);
}

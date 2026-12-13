using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;

namespace Workbench.Tests.App;

/// <summary>
/// WB-029 acceptance, headless: the main window built from the real composition root shows the
/// navigation between Sessions, Needs you, Settings and Doctor, each with an empty screen.
/// </summary>
public sealed class MainWindowTests(HeadlessSetup headless)
{
    public static TheoryData<int, string, Type> Pages => new()
    {
        { 0, "Sessions", typeof(SessionsView) },
        { 1, "Needs you", typeof(NeedsYouView) },
        { 2, "Settings", typeof(SettingsView) },
        { 3, "Doctor", typeof(DoctorView) },
    };

    [Fact]
    public Task WindowListsTheFourPagesInOrderAndOpensOnSessions() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            var navigation = window.FindControl<ListBox>("Navigation")!;
            var titles = navigation.GetRealizedContainers()
                .Select(container => container.GetVisualDescendants().OfType<TextBlock>().Single().Text)
                .ToList();

            Assert.Equal(["Sessions", "Needs you", "Settings", "Doctor"], titles);
            Assert.Equal(0, navigation.SelectedIndex);
            Assert.IsType<SessionsView>(ShownPage(window));
            Assert.Equal("Squad Workbench", window.Title);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [MemberData(nameof(Pages))]
    public Task SelectingAPageShowsItsEmptyScreen(int index, string title, Type viewType) => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            // Start somewhere else so every page, Sessions included, is reached by a selection change.
            window.FindControl<ListBox>("Navigation")!.SelectedIndex = index == 3 ? 0 : 3;
            Dispatcher.UIThread.RunJobs();

            window.FindControl<ListBox>("Navigation")!.SelectedIndex = index;
            Dispatcher.UIThread.RunJobs();

            var page = ShownPage(window);
            Assert.IsType(viewType, page);
            var texts = page.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();
            Assert.Equal(title, texts[0]);
            var empty = Assert.Single(texts.Skip(1));
            Assert.False(string.IsNullOrWhiteSpace(empty));
            Assert.Equal(app.Get<INavigator>().Current, ((PageViewModel)page.DataContext!).Page);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task NavigatingFromAViewModelMovesTheSelection() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            app.Get<INavigator>().Show(AppPage.Doctor);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(3, window.FindControl<ListBox>("Navigation")!.SelectedIndex);
            Assert.IsType<DoctorView>(ShownPage(window));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task ErrorBannerIsHiddenUntilAnErrorIsReportedAndDismissHidesIt() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            var banner = window.FindControl<Border>("ErrorBanner")!;
            Assert.False(banner.IsVisible);

            app.Get<ErrorSurface>().Report("Something broke.");
            Dispatcher.UIThread.RunJobs();

            Assert.True(banner.IsVisible);
            Assert.Equal("Something broke.", window.FindControl<TextBlock>("ErrorMessage")!.Text);

            app.Get<ErrorSurface>().DismissCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.False(banner.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    internal static MainWindow ShowMainWindow(TestAppHost app)
    {
        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static UserControl ShownPage(MainWindow window)
    {
        var host = window.FindControl<ContentControl>("PageHost")!;
        return host.GetVisualDescendants().OfType<UserControl>().Single();
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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
            var texts = page.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && !block.GetVisualAncestors().OfType<Button>().Any()).Select(block => block.Text).ToList();
            Assert.Equal(title, texts[0]);
            // Settings and Doctor also show the notification status line (WB-043).
            var hasNotificationStatus = index is 2 or 3;
            var rest = texts.Skip(1).ToList();
            Assert.Equal(hasNotificationStatus ? 2 : 1, rest.Count);
            var empty = rest[0];
            Assert.False(string.IsNullOrWhiteSpace(empty));
            if (hasNotificationStatus)
            {
                Assert.StartsWith("Notifications are unsupported: ", rest[1], StringComparison.Ordinal);
            }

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

    /// <summary>RAI advisory: information is shown with the informational brushes, errors with the critical ones.</summary>
    [Fact]
    public Task InformationAndErrorsUseDifferentBannerBrushes() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            var banner = window.FindControl<Border>("ErrorBanner")!;
            var message = window.FindControl<TextBlock>("ErrorMessage")!;
            var surface = app.Get<ErrorSurface>();

            surface.Inform("Logging to files is not set up yet.");
            Dispatcher.UIThread.RunJobs();
            Assert.True(banner.IsVisible);
            Assert.Same(Resource(window, "NotificationCardInformationBackgroundBrush"), banner.Background);
            Assert.Same(Resource(window, "SystemControlHighlightAccentBrush"), banner.BorderBrush);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(message));

            surface.Report("Something broke.");
            Dispatcher.UIThread.RunJobs();
            Assert.Same(Resource(window, "NotificationCardErrorBackgroundBrush"), banner.Background);
            Assert.Same(Resource(window, "SystemControlErrorTextForegroundBrush"), banner.BorderBrush);
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(message));
            Assert.NotSame(Resource(window, "NotificationCardInformationBackgroundBrush"), Resource(window, "NotificationCardErrorBackgroundBrush"));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>RAI advisory: Tab reaches the page list before "Open log folder".</summary>
    [Fact]
    public Task TabReachesThePageListBeforeOpenLogFolder() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            var navigation = window.FindControl<ListBox>("Navigation")!;
            var openLogFolder = window.FindControl<Button>("OpenLogFolder")!;

            // Press Tab from the window and record where focus goes until it comes round again.
            var order = new List<IInputElement>();
            for (var press = 0; press < 50; press++)
            {
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                var focused = window.FocusManager?.GetFocusedElement();
                if (focused is null || order.Contains(focused))
                {
                    break;
                }

                order.Add(focused);
            }

            var pageList = order.FindIndex(element => element is Visual visual && (visual == navigation || navigation.IsVisualAncestorOf(visual)));
            var button = order.IndexOf(openLogFolder);
            Assert.True(pageList >= 0, "Tab never reaches the page list.");
            Assert.True(button >= 0, "Tab never reaches Open log folder.");
            Assert.True(pageList < button, $"Tab reaches Open log folder (stop {button}) before the page list (stop {pageList}).");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>RAI advisory: each navigation item is named by its page title for screen readers.</summary>
    [Fact]
    public Task NavigationItemsAreNamedByTheirTitles() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = ShowMainWindow(app);
        try
        {
            var names = window.FindControl<ListBox>("Navigation")!.GetRealizedContainers()
                .Select(AutomationProperties.GetName)
                .ToList();

            Assert.Equal(["Sessions", "Needs you", "Settings", "Doctor"], names);
        }
        finally
        {
            window.Close();
        }
    });

    private static object? Resource(Window window, string key)
    {
        Assert.True(window.TryFindResource(key, window.ActualThemeVariant, out var value), $"The theme has no resource {key}.");
        return value;
    }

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

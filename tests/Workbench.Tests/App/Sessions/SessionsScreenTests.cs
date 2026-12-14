using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using SessionFeed = Workbench.App.Sessions.SessionFeed;

namespace Workbench.Tests.App.Sessions;

/// <summary>WB-031 acceptance: the Sessions screen groups sessions, updates live, and opens a row.</summary>
public sealed class SessionsScreenTests(HeadlessSetup headless)
{
    private static readonly DateTimeOffset T0 = ManualTimeProvider.DefaultStart;

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Feed = new SessionFeed(Manager, Ui, Time);
            Navigator = new Navigator();
            View = new SessionsViewModel(Feed, Navigator, Ui, Time);
        }

        public FakeSessionManager Manager { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public ManualUiDispatcher Ui { get; } = new();

        public SessionFeed Feed { get; }

        public Navigator Navigator { get; }

        public SessionsViewModel View { get; }

        public void Pump()
        {
            Time.Advance(SessionFeed.DefaultInterval);
            Ui.Drain();
        }

        public void Dispose()
        {
            View.Dispose();
            Feed.Dispose();
        }
    }

    private static SessionInfo Make(SessionId id, SessionStatus status, int minute, string dir = "/work/alpha") =>
        FakeSessionManager.Info(id, status, dir, "prompt " + id.Value.ToString()[..4], T0.AddMinutes(minute), endedAt: status is SessionStatus.Completed or SessionStatus.Failed or SessionStatus.Stopped ? T0.AddMinutes(minute) : null);

    [Fact]
    public Task SessionsAreGroupedAndOrdered() => headless.RunAsync(() =>
    {
        var manager = new FakeSessionManager();
        using (var empty = new Rig2(manager))
        {
            Assert.True(empty.View.IsEmpty);
        }

        SessionId a = SessionId.New(), b = SessionId.New(), c = SessionId.New(), d = SessionId.New(), e = SessionId.New();
        manager.Seed(Make(a, SessionStatus.Running, 1));
        manager.Seed(Make(b, SessionStatus.Running, 5));
        manager.Seed(Make(c, SessionStatus.AwaitingApproval, 3));
        manager.Seed(Make(d, SessionStatus.Completed, 2));
        manager.Seed(Make(e, SessionStatus.Failed, 8));
        using var rig2 = new Rig2(manager);
        Assert.Equal([c.Value], rig2.View.NeedsYou.Select(r => r.Id.Value));
        Assert.Equal([b.Value, a.Value], rig2.View.Running.Select(r => r.Id.Value));
        Assert.Equal([e.Value, d.Value], rig2.View.Finished.Select(r => r.Id.Value));
        Assert.False(rig2.View.IsEmpty);
        Assert.Equal("Running (2)", rig2.View.RunningHeading);
    });

    private sealed class Rig2 : IDisposable
    {
        public Rig2(FakeSessionManager manager)
        {
            var feed = new SessionFeed(manager, Ui, Time);
            Feed = feed;
            View = new SessionsViewModel(feed, new Navigator(), Ui, Time);
        }

        public ManualTimeProvider Time { get; } = new();

        public ManualUiDispatcher Ui { get; } = new();

        public SessionFeed Feed { get; }

        public SessionsViewModel View { get; }

        public void Dispose()
        {
            View.Dispose();
            Feed.Dispose();
        }
    }

    [Fact]
    public Task ASessionMovesBetweenGroupsAsItsStatusChanges() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var id = SessionId.New();
        rig.Manager.Raise(SessionNotificationKind.Added, Make(id, SessionStatus.Running, 1));
        rig.Pump();
        var row = Assert.Single(rig.View.Running);

        rig.Manager.Raise(SessionNotificationKind.Changed, Make(id, SessionStatus.AwaitingInput, 2));
        rig.Pump();
        Assert.Empty(rig.View.Running);
        Assert.Same(row, Assert.Single(rig.View.NeedsYou));

        rig.Manager.Raise(SessionNotificationKind.Changed, Make(id, SessionStatus.Completed, 3));
        rig.Pump();
        Assert.Empty(rig.View.NeedsYou);
        Assert.Same(row, Assert.Single(rig.View.Finished));
        Assert.Equal("Completed", row.StatusText);
        Assert.True(rig.View.HasFinished);
        Assert.False(rig.View.HasRunning);
    });

    [Fact]
    public Task ElapsedTimeTicksWhileRunningAndStopsWhenNothingRuns() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var id = SessionId.New();
        rig.Manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(id, at: rig.Time.GetUtcNow()));
        rig.Pump();
        var row = Assert.Single(rig.View.Running);
        var before = row.Elapsed;

        rig.Time.Advance(TimeSpan.FromSeconds(75));
        rig.Ui.Drain();
        Assert.NotEqual(before, row.Elapsed);
        Assert.Contains("1", row.Elapsed, StringComparison.Ordinal);

        rig.Manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.Completed, at: rig.Time.GetUtcNow(), endedAt: rig.Time.GetUtcNow()));
        rig.Pump();
        var frozen = row.Elapsed;
        rig.Time.Advance(TimeSpan.FromMinutes(5));
        rig.Ui.Drain();
        Assert.Equal(frozen, row.Elapsed);
    });

    [Fact]
    public Task OpeningARowShowsTheSessionDetail() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var id = SessionId.New();
        rig.Manager.Raise(SessionNotificationKind.Added, Make(id, SessionStatus.Running, 1));
        rig.Pump();

        rig.View.Running[0].OpenCommand.Execute(null);

        Assert.Equal(id, rig.Navigator.CurrentSession);
        Assert.Equal(AppPage.Sessions, rig.Navigator.Current);
        rig.Navigator.Show(AppPage.Settings);
        Assert.Null(rig.Navigator.CurrentSession);
    });

    [Fact]
    public Task EmptyListShowsTheEmptyStateAndNoSections() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var view = window.GetVisualDescendants().OfType<SessionsView>().Single();
            Assert.True(view.FindControl<TextBlock>("EmptyState")!.IsEffectivelyVisible);
            Assert.False(view.FindControl<StackPanel>("RunningSection")!.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task EnterOnAFocusedRowOpensTheSessionAndDetailReplacesThePage() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var id = SessionId.New();
        app.Sessions.Seed(Make(id, SessionStatus.Running, 1));
        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var row = window.GetVisualDescendants().OfType<Button>().First(b => b.Command is not null && b.DataContext is SessionRowViewModel);
            Assert.False(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(row)));
            row.Focus();
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(id, app.Get<INavigator>().CurrentSession);
            var detail = window.GetVisualDescendants().OfType<SessionDetailView>().Single();
            Assert.Equal(id, ((SessionDetailViewModel)detail.DataContext!).Id);

            ((SessionDetailViewModel)detail.DataContext!).BackCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Null(app.Get<INavigator>().CurrentSession);
            Assert.Single(window.GetVisualDescendants().OfType<SessionsView>());
        }
        finally
        {
            window.Close();
        }
    });
}

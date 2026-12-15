using Microsoft.Extensions.Logging.Abstractions;
using Workbench.App.Approvals;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Tray;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.App.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.App;

/// <summary>
/// WB-041 acceptance: three states driven by the sessions and the Needs you count, a menu that
/// does what it says, and an app that carries on when the tray cannot be created.
/// </summary>
public sealed class TrayTests
{
    private sealed class FakePresenter : ITrayPresenter
    {
        public bool Available { get; set; } = true;

        public bool Throws { get; set; }

        public TrayMenuActions? Actions { get; private set; }

        public List<TrayStatus> Shown { get; } = [];

        public bool Disposed { get; private set; }

        public bool TryCreate(TrayMenuActions actions, TrayStatus initial)
        {
            if (Throws)
            {
                throw new InvalidOperationException("no tray host");
            }

            Actions = actions;
            Shown.Add(initial);
            return Available;
        }

        public void Update(TrayStatus status) => Shown.Add(status);

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeQuit : IQuitFlow
    {
        public int Quits { get; private set; }

        public Task RequestQuitAsync()
        {
            Quits++;
            return Task.CompletedTask;
        }
    }

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Navigator = new Navigator();
            Feed = new SessionFeed(Manager, Ui, Time);
            var list = new NeedsYouList(Manager, Broker);
            List = list;
            NeedsYou = new NeedsYouFeed(list, Broker, Manager, Navigator, Ui);
            Controller = new TrayController(NeedsYou, Feed, Presenter, Shell, Quit, Navigator, Ui, NullLogger<TrayController>.Instance);
            Manager.Origins = request => Origins.TryGetValue(request.SessionId, out var id)
                ? new ApprovalOrigin(id, ApprovalMember.Coordinator)
                : null;
        }

        public FakeSessionManager Manager { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public ManualUiDispatcher Ui { get; } = new();

        public ApprovalBroker Broker { get; } = new();

        public Navigator Navigator { get; }

        public SessionFeed Feed { get; }

        public NeedsYouList List { get; }

        public NeedsYouFeed NeedsYou { get; }

        public FakePresenter Presenter { get; } = new();

        public RecordingAppShell Shell { get; } = new();

        public FakeQuit Quit { get; } = new();

        public TrayController Controller { get; }

        public Dictionary<string, SessionId> Origins { get; } = [];

        /// <summary>Lets the feeds apply what the manager raised, as one flush and one UI turn would.</summary>
        public void Settle()
        {
            Time.Advance(SessionFeed.DefaultInterval);
            Ui.Drain();
        }

        public void Dispose()
        {
            Controller.Dispose();
            NeedsYou.Dispose();
            List.Dispose();
            Feed.Dispose();
        }
    }

    private static SessionInfo Session(SessionId id, SessionStatus status) => FakeSessionManager.Info(id, status);

    [Fact]
    public void NoSessionsAndNothingPendingIsIdle()
    {
        var status = TrayStatus.From([], 0);

        Assert.Equal(TrayState.Idle, status.State);
        Assert.Equal("Squad Workbench: idle", status.Tooltip);
        Assert.Equal("Needs you", status.NeedsYouMenuText);
    }

    [Fact]
    public void FinishedSessionsDoNotCountAsRunning()
    {
        var status = TrayStatus.From(
            [Session(SessionId.New(), SessionStatus.Completed), Session(SessionId.New(), SessionStatus.Failed), Session(SessionId.New(), SessionStatus.Stopped)],
            0);

        Assert.Equal(TrayState.Idle, status.State);
    }

    [Fact]
    public void ARunningSessionIsRunningAndNeedsYouWinsOverRunning()
    {
        var running = TrayStatus.From([Session(SessionId.New(), SessionStatus.Running), Session(SessionId.New(), SessionStatus.Running)], 0);
        var needs = TrayStatus.From([Session(SessionId.New(), SessionStatus.Running)], 3);

        Assert.Equal(TrayState.Running, running.State);
        Assert.Equal("Squad Workbench: 2 sessions running", running.Tooltip);
        Assert.Equal(TrayState.NeedsYou, needs.State);
        Assert.Equal("Squad Workbench: 3 things need you", needs.Tooltip);
        Assert.Equal("Needs you (3)", needs.NeedsYouMenuText);
        Assert.Equal("Squad Workbench: 1 thing needs you", TrayStatus.From([], 1).Tooltip);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-2, null)]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "9+")]
    [InlineData(12, "9+")]
    public void ThePendingCountIsDrawnAsAtMostNinePlus(int pending, string? expected) =>
        Assert.Equal(expected, TrayIconRenderer.CountText(pending));

    [Fact]
    public void TheIconShowsTheStateAtStartAndFollowsSessionsAndApprovals()
    {
        using var rig = new Rig();
        rig.Controller.Start();
        Assert.True(rig.Controller.IsAvailable);
        Assert.Equal(TrayState.Idle, rig.Controller.Shown?.State);

        var id = SessionId.New();
        rig.Manager.Raise(SessionNotificationKind.Added, Session(id, SessionStatus.Running));
        rig.Settle();
        Assert.Equal(TrayState.Running, rig.Presenter.Shown[^1].State);

        // An approval for that session: the icon turns to needs-you with the count.
        var request = new ApprovalRequest
        {
            Id = ApprovalId.New(),
            SessionId = "runtime-1",
            Kind = PermissionKind.Shell,
            RuntimeKind = "shell",
            Title = "Run",
            CommandOrTarget = "dotnet build",
            Paths = [],
            Urls = [],
            RequestedAt = ManualTimeProvider.DefaultStart,
        };
        rig.Origins[request.SessionId] = id;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        _ = rig.Broker.RequestAsync(request, cancel.Token);
        rig.Settle();
        Assert.Equal(new TrayStatus(TrayState.NeedsYou, 1, 1), rig.Presenter.Shown[^1]);

        // The session ends and the approval goes with it: back to idle.
        rig.Manager.Raise(SessionNotificationKind.Changed, Session(id, SessionStatus.Completed));
        cancel.Cancel();
        rig.Settle();
        Assert.Equal(TrayState.Idle, rig.Presenter.Shown[^1].State);
    }

    [Fact]
    public void AnUnchangedStatusDoesNotRedrawTheIcon()
    {
        using var rig = new Rig();
        rig.Controller.Start();
        var id = SessionId.New();
        rig.Manager.Raise(SessionNotificationKind.Added, Session(id, SessionStatus.Running));
        rig.Settle();
        var shown = rig.Presenter.Shown.Count;

        // A newer copy of the same running session changes nothing the tray shows.
        rig.Manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(id, SessionStatus.Running, at: new DateTimeOffset(2026, 1, 1, 9, 5, 0, TimeSpan.Zero)));
        rig.Settle();

        Assert.Equal(shown, rig.Presenter.Shown.Count);
    }

    [Fact]
    public void TheMenuOpensTheWindowTheInboxAndQuits()
    {
        using var rig = new Rig();
        rig.Controller.Start();
        var actions = rig.Presenter.Actions!;

        actions.Open();
        Assert.Equal(1, rig.Shell.Shows);
        Assert.Equal(AppPage.Sessions, rig.Navigator.Current);

        actions.NeedsYou();
        Assert.Equal(2, rig.Shell.Shows);
        Assert.Equal(AppPage.NeedsYou, rig.Navigator.Current);

        actions.Quit();
        Assert.Equal(1, rig.Quit.Quits);
    }

    [Fact]
    public void WhenTheTrayCannotBeCreatedTheAppCarriesOn()
    {
        using var rig = new Rig();
        rig.Presenter.Throws = true;

        rig.Controller.Start();

        Assert.False(rig.Controller.IsAvailable);
        Assert.Null(rig.Controller.Shown);

        // Sessions still flow and nothing throws.
        rig.Manager.Raise(SessionNotificationKind.Added, Session(SessionId.New(), SessionStatus.Running));
        rig.Settle();
        Assert.Empty(rig.Presenter.Shown);
    }

    [Fact]
    public void ATrayThatReportsItselfUnreachableIsNotAvailable()
    {
        using var rig = new Rig();
        rig.Presenter.Available = false;

        rig.Controller.Start();

        Assert.False(rig.Controller.IsAvailable);
    }

    [Fact]
    public void DisposingRemovesTheIcon()
    {
        var rig = new Rig();
        rig.Controller.Start();

        rig.Dispose();

        Assert.True(rig.Presenter.Disposed);
    }
}

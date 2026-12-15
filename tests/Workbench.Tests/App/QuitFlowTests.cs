using Microsoft.Extensions.Logging.Abstractions;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;
using Workbench.Tests.App.Sessions;

namespace Workbench.Tests.App;

internal sealed class RecordingAppShell : IAppShell
{
    public int Shows { get; private set; }

    public int Hides { get; private set; }

    public int Exits { get; private set; }

    public void ShowMainWindow() => Shows++;

    public void HideMainWindow() => Hides++;

    public void Exit() => Exits++;
}

/// <summary>
/// WB-042 acceptance: close hides while a tray exists and quits without one; quit is immediate
/// when nothing runs, asks when something does, stops every session, and never exits with one left.
/// </summary>
public sealed class QuitFlowTests
{
    private sealed class FakeConfirmation : IQuitConfirmation
    {
        public bool Answer { get; set; } = true;

        public List<int> Asked { get; } = [];

        public Task<bool> ConfirmAsync(int runningSessions)
        {
            Asked.Add(runningSessions);
            return Task.FromResult(Answer);
        }
    }

    private sealed class Rig
    {
        public Rig(bool tray = true)
        {
            Tray = tray;
            Flow = new QuitFlow(Manager, Broker, Confirm, Shell, () => Tray, Errors, NullLogger<QuitFlow>.Instance);
        }

        public bool Tray { get; set; }

        public FakeSessionManager Manager { get; } = new();

        public ApprovalBroker Broker { get; } = new();

        public FakeConfirmation Confirm { get; } = new();

        public RecordingAppShell Shell { get; } = new();

        public ErrorSurface Errors { get; } = new();

        public QuitFlow Flow { get; }

        public SessionId AddRunning()
        {
            var id = SessionId.New();
            Manager.Seed(FakeSessionManager.Info(id, SessionStatus.Running));
            return id;
        }
    }

    private static ApprovalRequest Ask() => new()
    {
        Id = ApprovalId.New(),
        SessionId = "session",
        Kind = PermissionKind.Shell,
        RuntimeKind = "shell",
        Title = "title",
        CommandOrTarget = "dotnet build",
        RequestedAt = DateTimeOffset.UnixEpoch,
    };

    [Fact]
    public async Task QuitDeniesEveryPendingApprovalBeforeStoppingAndNoneCanThenBeAllowed()
    {
        var rig = new Rig();
        rig.AddRunning();
        var first = Ask();
        var second = Ask();
        var firstTask = rig.Broker.RequestAsync(first, TestContext.Current.CancellationToken);
        var secondTask = rig.Broker.RequestAsync(second, TestContext.Current.CancellationToken);
        var pendingWhenStopping = -1;
        var resolvedBeforeStop = false;
        rig.Manager.OnStopAll = () =>
        {
            pendingWhenStopping = rig.Broker.Pending.Count;
            resolvedBeforeStop = firstTask.IsCompleted && secondTask.IsCompleted;
            // A click on Allow during the stop grace period.
            Assert.False(rig.Broker.TryDecide(first.Id, ApprovalDecision.AllowOnce));
        };

        await rig.Flow.RequestQuitAsync();

        Assert.Equal(0, pendingWhenStopping);
        Assert.True(resolvedBeforeStop);
        Assert.Equal(ApprovalState.Denied, (await firstTask).State);
        Assert.Equal(ApprovalState.Denied, (await secondTask).State);
        Assert.False(rig.Broker.TryDecide(second.Id, ApprovalDecision.AllowOnce));
        Assert.Equal(1, rig.Shell.Exits);
    }

    [Fact]
    public async Task AnApprovalAnnouncedWhileTheSessionsStopIsDeniedToo()
    {
        var rig = new Rig();
        rig.AddRunning();
        var late = Ask();
        Task<ApprovalResolution>? lateTask = null;
        rig.Manager.OnStopAll = () => lateTask = rig.Broker.RequestAsync(late, TestContext.Current.CancellationToken);

        await rig.Flow.RequestQuitAsync();

        Assert.NotNull(lateTask);
        Assert.Equal(ApprovalState.Denied, (await lateTask).State);
        Assert.Empty(rig.Broker.Pending);
    }

    [Fact]
    public async Task DecliningTheQuitLeavesPendingApprovalsAlone()
    {
        var rig = new Rig();
        rig.AddRunning();
        rig.Confirm.Answer = false;
        var request = Ask();
        var task = rig.Broker.RequestAsync(request, TestContext.Current.CancellationToken);

        await rig.Flow.RequestQuitAsync();

        Assert.False(task.IsCompleted);
        Assert.Single(rig.Broker.Pending);
    }

    [Fact]
    public void ClosingTheWindowHidesItWhileATrayIsReachable()
    {
        var rig = new Rig();

        Assert.True(rig.Flow.OnWindowClosing(byUser: true));

        Assert.Equal(1, rig.Shell.Hides);
        Assert.Equal(0, rig.Shell.Exits);
    }

    [Fact]
    public async Task WithNoTrayClosingFollowsTheQuitFlow()
    {
        var rig = new Rig(tray: false);

        Assert.True(rig.Flow.OnWindowClosing(byUser: true));
        await Task.Yield();

        Assert.Equal(0, rig.Shell.Hides);
        Assert.Equal(1, rig.Shell.Exits);
    }

    [Fact]
    public void ACloseThatIsNotTheUsersOrComesDuringExitGoesAhead()
    {
        var rig = new Rig();
        Assert.False(rig.Flow.OnWindowClosing(byUser: false));

        rig.Flow.MarkExiting();
        Assert.False(rig.Flow.OnWindowClosing(byUser: true));
        Assert.Equal(0, rig.Shell.Hides);
    }

    [Fact]
    public async Task QuitWithNoRunningSessionsExitsAtOnceWithoutAsking()
    {
        var rig = new Rig();
        rig.Manager.Seed(FakeSessionManager.Info(SessionId.New(), SessionStatus.Completed));

        await rig.Flow.RequestQuitAsync();

        Assert.Empty(rig.Confirm.Asked);
        Assert.Equal(1, rig.Shell.Exits);
    }

    [Fact]
    public async Task QuitWithRunningSessionsAsksShowingTheWindowAndDecliningKeepsEverything()
    {
        var rig = new Rig();
        rig.AddRunning();
        rig.AddRunning();
        rig.Confirm.Answer = false;

        await rig.Flow.RequestQuitAsync();

        Assert.Equal([2], rig.Confirm.Asked);
        Assert.Equal(1, rig.Shell.Shows);
        Assert.Equal(0, rig.Shell.Exits);
        Assert.Empty(rig.Manager.StoppedAll);
        Assert.False(rig.Flow.IsExiting);

        // Declining leaves it possible to quit later.
        rig.Confirm.Answer = true;
        await rig.Flow.RequestQuitAsync();
        Assert.Equal(1, rig.Shell.Exits);
    }

    [Fact]
    public async Task ConfirmedQuitStopsEverySessionBeforeExiting()
    {
        var rig = new Rig();
        rig.AddRunning();

        await rig.Flow.RequestQuitAsync();

        Assert.Single(rig.Manager.StoppedAll);
        Assert.Equal(1, rig.Shell.Exits);
        Assert.True(rig.Flow.IsExiting);
    }

    [Fact]
    public async Task ASessionThatWillNotStopKeepsTheAppOpenAndSaysSo()
    {
        var rig = new Rig();
        rig.AddRunning();
        rig.Manager.StopAllEnds = false;

        await rig.Flow.RequestQuitAsync();

        Assert.Equal(0, rig.Shell.Exits);
        Assert.False(rig.Flow.IsExiting);
        Assert.Contains("did not stop", rig.Errors.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStopThatThrowsStillChecksWhatIsLeft()
    {
        var rig = new Rig();
        rig.AddRunning();
        rig.Manager.StopAllEnds = false;
        rig.Manager.StopAllFailure = new IOException("boom");

        await rig.Flow.RequestQuitAsync();

        Assert.Equal(0, rig.Shell.Exits);
        Assert.NotNull(rig.Errors.Message);
    }

    [Fact]
    public async Task AQuitWhileOneIsInProgressIsIgnored()
    {
        var rig = new Rig();
        rig.AddRunning();
        var gate = new TaskCompletionSource<bool>();
        var slow = new SlowConfirmation(gate.Task);
        var flow = new QuitFlow(rig.Manager, rig.Broker, slow, rig.Shell, () => true, rig.Errors, NullLogger<QuitFlow>.Instance);

        var first = flow.RequestQuitAsync();
        await flow.RequestQuitAsync();
        gate.SetResult(true);
        await first;

        Assert.Equal(1, slow.Calls);
        Assert.Equal(1, rig.Shell.Exits);
    }

    private sealed class SlowConfirmation(Task<bool> answer) : IQuitConfirmation
    {
        public int Calls { get; private set; }

        public Task<bool> ConfirmAsync(int runningSessions)
        {
            Calls++;
            return answer;
        }
    }

    [Fact]
    public async Task TheConfirmationOffersQuitAndCancelAndAnswersOnce()
    {
        var one = new QuitConfirmationViewModel(1);
        var many = new QuitConfirmationViewModel(3);

        Assert.Contains("1 session", one.Message, StringComparison.Ordinal);
        Assert.Contains("3 sessions", many.Message, StringComparison.Ordinal);

        many.QuitCommand.Execute(null);
        many.CancelCommand.Execute(null);
        many.Dismiss();
        Assert.True(await many.Result);

        one.Dismiss();
        one.QuitCommand.Execute(null);
        Assert.False(await one.Result);
    }
}

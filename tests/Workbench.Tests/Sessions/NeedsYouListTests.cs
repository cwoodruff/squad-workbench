using Workbench.Core.Approvals;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>WB-039: one list of everything that needs the user, oldest first, consistent as it changes.</summary>
public sealed class NeedsYouListTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly SessionStopperOptions Quick = new()
    {
        Grace = TimeSpan.FromMilliseconds(300),
        ConfirmTimeout = TimeSpan.FromSeconds(3),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    private readonly JournalTestRoot _root = new();
    private readonly ManualTimeProvider _time = new();
    private readonly CancellationTokenSource _clock = new();
    private readonly ApprovalBroker _broker = new();
    private readonly List<SessionManager> _managers = [];

    public void Dispose()
    {
        _clock.Cancel();
        _clock.Dispose();
        foreach (var manager in _managers)
        {
            manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        _root.Dispose();
    }

    private SessionManager Create(string scenario)
    {
        var manager = new SessionManager(
            new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time),
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            _broker,
            8,
            _time);
        _managers.Add(manager);
        return manager;
    }

    private static StartSessionRequest StartRequest() =>
        new() { WorkingDirectory = Path.GetTempPath(), Prompt = "do it" };

    private void PlayThrough() =>
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_clock.IsCancellationRequested)
                {
                    await _time.AdvanceToNextTimerAsync(_clock.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // The test ended.
            }
        });

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public async Task AnEmptyListHasNoItems()
    {
        var manager = Create("awaiting-input");
        using var list = new NeedsYouList(manager, _broker);

        Assert.Empty(list.Items);
        Assert.Equal(0, list.Count);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ASessionAwaitingInputIsListedAndLeavesWhenInputIsSent()
    {
        var manager = Create("awaiting-input");
        using var list = new NeedsYouList(manager, _broker);
        var changes = 0;
        list.Changed += (_, _) => Interlocked.Increment(ref changes);

        var info = await manager.StartAsync(StartRequest(), Ct);
        await UntilAsync(() => list.Count == 1);

        var item = Assert.Single(list.Items);
        Assert.Equal(NeedsYouKind.Input, item.Kind);
        Assert.Equal(info.Id, item.SessionId);
        Assert.Null(item.Approval);

        PlayThrough();
        await manager.SendAsync(info.Id, "go on", Ct);
        await UntilAsync(() => list.Count == 0);
        Assert.True(changes >= 2);
    }

    [Fact]
    public async Task APendingApprovalIsListedWithItsSessionAndLeavesTheMomentItIsAnswered()
    {
        PlayThrough();
        var manager = Create("one-approval");
        using var list = new NeedsYouList(manager, _broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        await UntilAsync(() => list.Items.Any(item => item.Kind == NeedsYouKind.Approval));

        var item = list.Items.Single(candidate => candidate.Kind == NeedsYouKind.Approval);
        Assert.Equal(info.Id, item.SessionId);
        Assert.Equal(_broker.Pending[0].Id, item.Approval!.Id);
        Assert.NotNull(item.Member);

        var seenGoneWhenChanged = 0;
        list.Changed += (_, _) =>
        {
            if (list.Items.All(other => other.Approval is null))
            {
                Interlocked.Exchange(ref seenGoneWhenChanged, 1);
            }
        };
        _broker.Decide(item.Approval.Id, ApprovalDecision.Deny);

        // The list is already up to date when Decide returns...
        Assert.DoesNotContain(list.Items, other => other.Approval?.Id == item.Approval.Id);
        // ...but Changed is raised by whichever thread first observes the change (a session or
        // transcript notification can win the race), so it may arrive just after Decide.
        await UntilAsync(() => Volatile.Read(ref seenGoneWhenChanged) == 1);
        await manager.WaitForEndAsync(info.Id, Ct);
    }

    [Fact]
    public async Task ItemsFromConcurrentSessionsAreOrderedOldestFirstAndCountedExactly()
    {
        var manager = Create("awaiting-input");
        using var list = new NeedsYouList(manager, _broker);

        var started = new List<SessionInfo>();
        for (var i = 0; i < 5; i++)
        {
            started.Add(await manager.StartAsync(StartRequest(), Ct));
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await UntilAsync(() => list.Count == 5);

        Assert.Equal(5, list.Count);
        Assert.Equal(list.Items.OrderBy(item => item.Since).Select(item => item.SessionId), list.Items.Select(item => item.SessionId));
        Assert.Equal(started.Select(info => info.Id.ToString()).Order(StringComparer.Ordinal), list.Items.Select(item => item.SessionId.ToString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ASessionThatEndsLeavesTheList()
    {
        var manager = Create("awaiting-input");
        using var list = new NeedsYouList(manager, _broker);
        var first = await manager.StartAsync(StartRequest(), Ct);
        var second = await manager.StartAsync(StartRequest(), Ct);
        await UntilAsync(() => list.Count == 2);

        await manager.StopAsync(first.Id, Ct);

        await UntilAsync(() => list.Count == 1);
        Assert.Equal(second.Id, list.Items.Single().SessionId);
        Assert.True(manager.Remove(first.Id));
        Assert.Equal(1, list.Count);
    }

    [Fact]
    public async Task AStoppedSessionTakesItsPendingApprovalsOutOfTheList()
    {
        var manager = Create("one-approval");
        using var list = new NeedsYouList(manager, _broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        PlayThrough();
        await UntilAsync(() => list.Items.Any(item => item.Kind == NeedsYouKind.Approval));

        await manager.StopAsync(info.Id, Ct);

        await UntilAsync(() => list.Count == 0);
        Assert.Empty(_broker.Pending);
    }

    [Fact]
    public async Task AChangeIsNotRaisedWhenTheListIsTheSame()
    {
        var manager = Create("awaiting-input");
        using var list = new NeedsYouList(manager, _broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        await UntilAsync(() => list.Count == 1);
        var changes = 0;
        list.Changed += (_, _) => Interlocked.Increment(ref changes);

        // A refused send changes nothing.
        await manager.SendAsync(info.Id, "  ", Ct);

        Assert.Equal(0, changes);
        Assert.Equal(1, list.Count);
    }

    [Fact]
    public async Task ADisposedListStopsFollowing()
    {
        var manager = Create("awaiting-input");
        var list = new NeedsYouList(manager, _broker);
        list.Dispose();
        list.Dispose();

        await manager.StartAsync(StartRequest(), Ct);
        await Task.Delay(100, Ct);

        Assert.Empty(list.Items);
    }
}

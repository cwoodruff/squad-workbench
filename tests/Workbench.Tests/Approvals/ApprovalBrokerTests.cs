using Workbench.Core.Approvals;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Approvals;

/// <summary>
/// WB-035: the real <see cref="ApprovalBroker"/> alone (it never allows without a decision, answers
/// concurrent requests independently, cancels on its token) and under a real
/// <see cref="SessionManager"/> over the fake runtime (the session moves to AwaitingApproval and
/// back, and stopping it cancels its approvals).
/// </summary>
public sealed class ApprovalBrokerTests : IDisposable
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

    private static ApprovalRequest Request(PermissionKind kind = PermissionKind.Shell, string session = "session", string? toolCallId = null) => new()
    {
        Id = ApprovalId.New(),
        SessionId = session,
        ToolCallId = toolCallId,
        Kind = kind,
        RuntimeKind = kind.ToString(),
        Title = "title",
        CommandOrTarget = "dotnet build",
        RequestedAt = DateTimeOffset.UnixEpoch,
    };

    /// <summary>The criterion "never resolves to allowed without an explicit decision, proven by a test that waits".</summary>
    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Security", "SEC-03")]
    public async Task APendingApprovalNeverResolvesWithoutADecision()
    {
        var broker = new ApprovalBroker();
        var request = Request();

        var task = broker.RequestAsync(request, Ct);
        await Task.Delay(300, Ct);
        await Task.Yield();

        Assert.False(task.IsCompleted);
        Assert.Equal(request.Id, Assert.Single(broker.Pending).Id);

        broker.Decide(request.Id, ApprovalDecision.AllowOnce);
        Assert.Equal(ApprovalResolution.Allowed, await task.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.Empty(broker.Pending);
    }

    [Fact]
    public async Task ADenyIsDeniedAndAnUnknownIdOrALateDecisionChangesNothing()
    {
        var broker = new ApprovalBroker();
        var request = Request();
        var task = broker.RequestAsync(request, Ct);

        broker.Decide(ApprovalId.New(), ApprovalDecision.AllowOnce);
        Assert.False(task.IsCompleted);

        broker.Decide(request.Id, ApprovalDecision.Deny);
        broker.Decide(request.Id, ApprovalDecision.AllowOnce);

        Assert.Equal(ApprovalResolution.Denied, await task);
        Assert.Throws<ArgumentNullException>(() => broker.Decide(request.Id, null!));
    }

    [Theory]
    [InlineData(PermissionKind.Unknown)]
    [InlineData((PermissionKind)99)]
    public async Task AnAlwaysDeniedKindIsDeniedAtOnceAndNeverPending(PermissionKind kind)
    {
        var broker = new ApprovalBroker();
        var request = Request(kind);

        var task = broker.RequestAsync(request, Ct);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Empty(broker.Pending);
        broker.Decide(request.Id, ApprovalDecision.AllowOnce);
        Assert.Equal(ApprovalResolution.Denied, await task);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledTokenCancelsWithoutThrowing(bool cancelledBeforeTheCall)
    {
        var broker = new ApprovalBroker();
        using var cts = new CancellationTokenSource();
        var request = Request();
        if (cancelledBeforeTheCall)
        {
            await cts.CancelAsync();
        }

        var task = broker.RequestAsync(request, cts.Token);
        if (!cancelledBeforeTheCall)
        {
            Assert.Single(broker.Pending);
            await cts.CancelAsync();
        }

        Assert.Equal(ApprovalResolution.Cancelled, await task);
        Assert.Empty(broker.Pending);
        broker.Decide(request.Id, ApprovalDecision.AllowOnce);
        Assert.Equal(ApprovalResolution.Cancelled, await task);
    }

    [Fact]
    public void ARequestIdIsUsedOnceAndMustBeValid()
    {
        var broker = new ApprovalBroker();
        var request = Request();
        _ = broker.RequestAsync(request, Ct);

        Assert.Throws<ArgumentException>(() => Discard(broker.RequestAsync(request, Ct)));
        Assert.Throws<ArgumentException>(() => Discard(broker.RequestAsync(request with { Id = default }, Ct)));
        Assert.Throws<ArgumentNullException>(() => Discard(broker.RequestAsync(null!, Ct)));

        // A decided request's id stays used.
        broker.Decide(request.Id, ApprovalDecision.Deny);
        Assert.Throws<ArgumentException>(() => Discard(broker.RequestAsync(request, Ct)));
    }

    private static void Discard(Task task)
    {
        GC.KeepAlive(task);
    }

    /// <summary>Several requests under one session id, one tool call id and across sessions, each decided on its own and out of order.</summary>
    [Fact]
    public async Task ConcurrentApprovalsAreEachAnsweredIndependently()
    {
        var broker = new ApprovalBroker();
        var requests = new[]
        {
            Request(PermissionKind.Url, "a", "call-1"),
            Request(PermissionKind.Shell, "a", "call-1"),
            Request(PermissionKind.Write, "a", "call-2"),
            Request(PermissionKind.Shell, "b", "call-1"),
        };
        var tasks = requests.Select(request => broker.RequestAsync(request, Ct)).ToArray();

        Assert.Equal(requests.Select(request => request.Id), broker.Pending.Select(request => request.Id));

        broker.Decide(requests[2].Id, ApprovalDecision.Deny);
        broker.Decide(requests[0].Id, ApprovalDecision.AllowOnce);
        Assert.Equal(ApprovalResolution.Denied, await tasks[2]);
        Assert.Equal(ApprovalResolution.Allowed, await tasks[0]);
        Assert.False(tasks[1].IsCompleted);
        Assert.False(tasks[3].IsCompleted);
        Assert.Equal([requests[1].Id, requests[3].Id], broker.Pending.Select(request => request.Id));

        broker.Decide(requests[3].Id, ApprovalDecision.AllowOnce);
        broker.Decide(requests[1].Id, ApprovalDecision.Deny);
        Assert.Equal(ApprovalResolution.Allowed, await tasks[3]);
        Assert.Equal(ApprovalResolution.Denied, await tasks[1]);
        Assert.Empty(broker.Pending);
    }

    /// <summary>Decisions, cancellations and new requests racing from many threads: each task ends once, with a valid resolution.</summary>
    [Fact]
    public async Task RacingDecisionsAndCancellationsEndEachRequestOnceWithAValidResolution()
    {
        var broker = new ApprovalBroker();
        const int count = 500;
        var sources = Enumerable.Range(0, count).Select(_ => new CancellationTokenSource()).ToArray();
        var requests = Enumerable.Range(0, count).Select(_ => Request()).ToArray();
        var tasks = new Task<ApprovalResolution>[count];

        await Parallel.ForAsync(0, count, Ct, (i, _) =>
        {
            tasks[i] = broker.RequestAsync(requests[i], sources[i].Token);
            return ValueTask.CompletedTask;
        });

        await Parallel.ForAsync(0, count, Ct, async (i, _) =>
        {
            if (i % 2 == 0)
            {
                broker.Decide(requests[i].Id, ApprovalDecision.AllowOnce);
            }
            else
            {
                await sources[i].CancelAsync();
            }

            broker.Decide(requests[i].Id, ApprovalDecision.Deny);
        });

        var resolutions = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.All(resolutions, resolution => Assert.True(resolution.IsValid));
        for (var i = 1; i < count; i += 2)
        {
            Assert.Equal(ApprovalResolution.Cancelled, resolutions[i]);
        }

        for (var i = 0; i < count; i += 2)
        {
            // AllowOnce came first on the same thread, so an even request is allowed.
            Assert.Equal(ApprovalResolution.Allowed, resolutions[i]);
        }

        Assert.Empty(broker.Pending);
        foreach (var source in sources)
        {
            source.Dispose();
        }
    }

    [Fact]
    [Trait("Security", "SEC-03")]
    public async Task ExpiredIsADenialAndNothingElseEverExpires()
    {
        var broker = new ApprovalBroker();
        var request = Request();
        var task = broker.RequestAsync(request, Ct);

        broker.Expire(request.Id);
        broker.Expire(request.Id);
        broker.Decide(request.Id, ApprovalDecision.AllowOnce);

        Assert.Equal(ApprovalResolution.Expired, await task);
        Assert.Same(ApprovalDecision.Deny, (await task).Decision);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public void TheBrokerHasNoMemberThatAllowsExceptDecide()
    {
        var methods = typeof(ApprovalBroker)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal);

        // TryDecide is Decide that reports whether it ended the request; allow is still only AllowOnce on a pending request.
        Assert.Equal(["Decide", "RequestAsync", "TryDecide", "add_PendingChanged", "get_Pending", "remove_PendingChanged"], methods);
    }

    [Fact]
    public async Task TryDecideSaysWhetherItEndedTheRequest()
    {
        var broker = new ApprovalBroker();
        var request = Request();
        var task = broker.RequestAsync(request, Ct);

        Assert.True(broker.TryDecide(request.Id, ApprovalDecision.AllowOnce));
        Assert.False(broker.TryDecide(request.Id, ApprovalDecision.Deny));
        Assert.Equal(ApprovalState.Allowed, (await task).State);

        var late = Request();
        var lateTask = broker.RequestAsync(late, Ct);
        broker.Expire(late.Id);
        Assert.False(broker.TryDecide(late.Id, ApprovalDecision.AllowOnce));
        Assert.Equal(ApprovalState.Expired, (await lateTask).State);
        Assert.False(broker.TryDecide(ApprovalId.New(), ApprovalDecision.AllowOnce));
    }

    // --- Under a session manager ---

    [Fact]
    public async Task AnApprovalMovesTheSessionToAwaitingApprovalAndBack()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("one-approval", broker);

        var info = await manager.StartAsync(StartRequest(), Ct);
        var held = await WaitForPendingAsync(broker, 1);
        Assert.Equal("touch marker.txt", held[0].CommandOrTarget);
        var waiting = await WaitForAsync(manager, info.Id, SessionStatus.AwaitingApproval);
        Assert.Equal(1, waiting.PendingApprovals);
        Assert.True(waiting.NeedsYou);

        broker.Decide(held[0].Id, ApprovalDecision.AllowOnce);
        var ended = await manager.WaitForEndAsync(info.Id, Ct);

        Assert.Equal(SessionStatus.Completed, ended.Status);
        Assert.Equal(0, ended.PendingApprovals);
        Assert.Equal(
            [SessionStatus.Running, SessionStatus.AwaitingApproval, SessionStatus.Running, SessionStatus.Completed],
            _root.Journal.Read(info.Id).StateChanges.Select(change => change.To));
    }

    [Fact]
    [Trait("Security", "SEC-03")]
    public async Task StoppingASessionCancelsItsApprovalsAndLeavesTheOthersAlone()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("stop-with-pending-approvals", broker);
        var other = Request(session: "another-session");
        var otherTask = broker.RequestAsync(other, Ct);

        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForPendingAsync(broker, 3);

        await manager.StopAsync(info.Id, Ct);

        Assert.Equal(SessionStatus.Stopped, manager.Find(info.Id)!.Status);
        Assert.Equal(other.Id, Assert.Single(broker.Pending).Id);
        Assert.False(otherTask.IsCompleted);
    }

    [Fact]
    public async Task ConcurrentApprovalsOfOneSessionAreEachAnsweredAndTheSessionLeavesAwaitingApprovalOnlyWhenNoneIsPending()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("concurrent-approvals", broker);

        var info = await manager.StartAsync(StartRequest(), Ct);

        // The runtime registers each request with the broker before it announces it, and the
        // session counts a request only when the pump applies its announcement (#204). So the
        // broker's count leads the session's: wait on the session's own count before asserting
        // its state, or the first announcement alone satisfies a wait on AwaitingApproval.
        var held = await WaitForPendingAsync(broker, 3);
        Assert.Equal(SessionStatus.AwaitingApproval, (await WaitForPendingApprovalsAsync(manager, info.Id, 3)).Status);

        broker.Decide(held[1].Id, ApprovalDecision.Deny);
        broker.Decide(held[2].Id, ApprovalDecision.AllowOnce);
        await WaitForPendingAsync(broker, 1);
        Assert.Equal(SessionStatus.AwaitingApproval, (await WaitForPendingApprovalsAsync(manager, info.Id, 1)).Status);

        broker.Decide(held[0].Id, ApprovalDecision.AllowOnce);
        var ended = await manager.WaitForEndAsync(info.Id, Ct);

        Assert.Equal(SessionStatus.Completed, ended.Status);
        Assert.Empty(broker.Pending);
    }

    private static StartSessionRequest StartRequest() =>
        new() { WorkingDirectory = Path.GetTempPath(), Prompt = "do it" };

    private static async Task<IReadOnlyList<ApprovalRequest>> WaitForPendingAsync(ApprovalBroker broker, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (broker.Pending.Count != count)
        {
            await Task.Delay(10, timeout.Token);
        }

        return broker.Pending;
    }

    private static async Task<SessionInfo> WaitForAsync(SessionManager manager, SessionId id, SessionStatus status)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (manager.Find(id)!.Status != status)
        {
            await Task.Delay(10, timeout.Token);
        }

        return manager.Find(id)!;
    }

    /// <summary>
    /// Waits until the session itself counts <paramref name="count"/> pending approvals, that is
    /// until the pump has applied every announcement and outcome behind that count (#204).
    /// </summary>
    private static async Task<SessionInfo> WaitForPendingApprovalsAsync(SessionManager manager, SessionId id, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var info = manager.Find(id)!;
        while (info.PendingApprovals != count)
        {
            await Task.Delay(10, timeout.Token);
            info = manager.Find(id)!;
        }

        return info;
    }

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

    private SessionManager Create(string scenario, IApprovalBroker broker)
    {
        var manager = new SessionManager(
            new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time),
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            broker,
            4,
            _time);
        _managers.Add(manager);
        return manager;
    }
}

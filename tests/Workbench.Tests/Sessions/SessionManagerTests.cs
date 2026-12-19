using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>WB-027: the manager starts, lists, stops and shuts down sessions and keeps the process record honest.</summary>
public sealed class SessionManagerTests : IDisposable
{
    private static readonly SessionStopperOptions Quick = new()
    {
        Grace = TimeSpan.FromMilliseconds(300),
        ConfirmTimeout = TimeSpan.FromSeconds(3),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    private readonly JournalTestRoot _root = new();

    private readonly ManualTimeProvider _time = new();

    private readonly List<SessionManager> _managers = [];

    private readonly CancellationTokenSource _clock = new();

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

    /// <summary>Moves the fake clock to each timer as it is armed, so a scripted scenario plays through.</summary>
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

    private static StartSessionRequest Request(string prompt = "do it") =>
        new() { WorkingDirectory = Path.GetTempPath(), Prompt = prompt };

    [Fact]
    public async Task ASessionThatCompletesEndsCompletedWithItsTranscriptAndNoProcessRecord()
    {
        PlayThrough();
        var manager = Create("plain-completion");

        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        var ended = await manager.WaitForEndAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Completed, ended.Status);
        var transcript = manager.Transcript(info.Id)!;
        Assert.Equal(TranscriptEntryKind.User, transcript[0].Kind);
        Assert.Contains(transcript, entry => entry.Text.Contains("Done.", StringComparison.Ordinal));
        Assert.Empty(Recorded(info.Id));
        Assert.Equal(SessionStatus.Completed, _root.Journal.Read(info.Id).End!.Status);
    }

    [Fact]
    [Trait("Category", "WB-059")]
    public async Task TheSessionInfoNamesItsJournalFileAndTheDefaultModel()
    {
        PlayThrough();
        var manager = Create("plain-completion");

        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await manager.WaitForEndAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.NotNull(info.JournalPath);
        Assert.True(File.Exists(info.JournalPath), "the journal path does not name the session's journal file");
        Assert.Equal(_root.Journal.Read(info.Id).Header.SessionId, info.Id);
        Assert.Equal(Path.Combine(_root.Journal.Directory, Path.GetFileName(info.JournalPath)), info.JournalPath);
        Assert.Null(info.Model);
    }

    [Fact]
    public async Task AFailingSessionEndsFailed()
    {
        PlayThrough();
        var manager = Create("failure");

        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        var ended = await manager.WaitForEndAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Failed, ended.Status);
    }

    [Fact]
    public async Task TheLimitRefusesAnotherStartAndSaysWhy()
    {
        var manager = Create("hang", limit: 2);
        await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await manager.StartAsync(Request(), TestContext.Current.CancellationToken);

        var refused = await Assert.ThrowsAsync<SessionLimitExceededException>(
            () => manager.StartAsync(Request(), TestContext.Current.CancellationToken));

        Assert.Equal(2, refused.Limit);
        Assert.Equal(2, manager.List().Count);
    }

    [Fact]
    public async Task ASlotFreesWhenASessionIsStopped()
    {
        var manager = Create("hang", limit: 1);
        var first = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await manager.StopAsync(first.Id, TestContext.Current.CancellationToken);

        var second = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Running, second.Status);
    }

    [Fact]
    public async Task TheProcessRecordExistsWhileRunningAndIsGoneAfterAStopThatEndsEveryProcess()
    {
        var manager = Create("agent-process");
        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);

        var records = Recorded(info.Id);
        Assert.NotEmpty(records);
        var table = new SystemProcessTable();
        Assert.All(records, record => Assert.NotNull(table.Capture(record.Pid)));

        await manager.StopAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, manager.Find(info.Id)!.Status);
        Assert.Empty(Recorded(info.Id));
        Assert.All(records, record => Assert.Null(table.Capture(record.Pid)));
    }

    [Fact]
    public async Task StoppingTwiceIsSafe()
    {
        var manager = Create("agent-process");
        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);

        await Task.WhenAll(
            manager.StopAsync(info.Id, TestContext.Current.CancellationToken),
            manager.StopAsync(info.Id, TestContext.Current.CancellationToken));
        await manager.StopAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Stopped, manager.Find(info.Id)!.Status);
    }

    [Fact]
    public async Task ShutdownStopsEverySessionAndLeavesNoProcessBehind()
    {
        var manager = Create("agent-process", limit: 3);
        var ids = new List<SessionId>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add((await manager.StartAsync(Request(), TestContext.Current.CancellationToken)).Id);
        }

        var pids = ids.SelectMany(id => Recorded(id)).Select(record => record.Pid).ToList();
        Assert.True(pids.Count >= 3);

        await manager.DisposeAsync();

        var table = new SystemProcessTable();
        Assert.All(pids, pid => Assert.Null(table.Capture(pid)));
        Assert.All(ids, id => Assert.Equal(SessionStatus.Stopped, manager.Find(id)!.Status));
        Assert.All(ids, id => Assert.Empty(Recorded(id)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => manager.StartAsync(Request(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConcurrentStartsNeverExceedTheLimit()
    {
        var manager = Create("hang", limit: 3);

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            try
            {
                await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
                return true;
            }
            catch (SessionLimitExceededException)
            {
                return false;
            }
        }));

        Assert.Equal(3, results.Count(started => started));
        Assert.Equal(3, manager.List().Count);
    }

    [Fact]
    public async Task AStartThatFailsIsFailedWithStartFailed()
    {
        var manager = Create(new ThrowingRuntime());

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.StartAsync(Request(), TestContext.Current.CancellationToken));

        var only = Assert.Single(manager.List());
        Assert.Equal(SessionStatus.Failed, only.Status);
        Assert.Equal(ExitReason.StartFailed, only.ExitReason);
        Assert.Empty(Recorded(only.Id));
    }

    [Fact]
    public async Task AStopDuringStartingEndsFailedStoppedBeforeStartAndFreesTheSlot()
    {
        var runtime = new BlockingRuntime();
        var manager = Create(runtime, limit: 1);
        var starting = manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await runtime.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        var id = Assert.Single(manager.List()).Id;
        Assert.Equal(SessionStatus.Starting, manager.Find(id)!.Status);

        await manager.StopAsync(id, TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => starting);
        var after = manager.Find(id)!;
        Assert.Equal(SessionStatus.Failed, after.Status);
        Assert.Equal(ExitReason.StoppedBeforeStart, after.ExitReason);
    }

    [Fact]
    public async Task NotificationsAnnounceAddedChangedAndEntries()
    {
        PlayThrough();
        var manager = Create("plain-completion");
        var kinds = new List<SessionNotificationKind>();
        var entries = 0;
        manager.SessionChanged += (_, note) =>
        {
            lock (kinds)
            {
                kinds.Add(note.Kind);
            }
        };
        manager.EntryRecorded += (_, _) => Interlocked.Increment(ref entries);

        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await manager.WaitForEndAsync(info.Id, TestContext.Current.CancellationToken);
        Assert.True(manager.Remove(info.Id));

        lock (kinds)
        {
            Assert.Equal(SessionNotificationKind.Added, kinds[0]);
            Assert.Contains(SessionNotificationKind.Changed, kinds);
            Assert.Equal(SessionNotificationKind.Removed, kinds[^1]);
        }

        Assert.True(entries > 0);
        Assert.Null(manager.Find(info.Id));
    }

    [Fact]
    public async Task ARunningSessionCannotBeRemoved()
    {
        var manager = Create("hang");
        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);

        Assert.False(manager.Remove(info.Id));
    }

    [Fact]
    public async Task AModelIsRefusedBeforeAnythingStartsWhenTheRuntimeCannotSelectOne()
    {
        // #163: the Copilot adapter reports ModelSelection = false (ADR-0004), as the fake does by default.
        var runtime = new RecordingRuntime("hang", modelSelection: false);
        var manager = Create(runtime);

        var refused = await Assert.ThrowsAsync<NotSupportedException>(
            () => manager.StartAsync(Request() with { Model = "claude-sonnet-5.5" }, TestContext.Current.CancellationToken));

        Assert.Contains("model", refused.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(runtime.Requests);
        Assert.Empty(manager.List());
        Assert.Empty(_root.Journal.ListSessions());
    }

    [Fact]
    public async Task AModelReachesTheRuntimeWhenItCanSelectOne()
    {
        var runtime = new RecordingRuntime("hang", modelSelection: true);
        var manager = Create(runtime);

        var info = await manager.StartAsync(
            Request() with { Agent = "squad", Model = "claude-sonnet-5.5" },
            TestContext.Current.CancellationToken);
        await manager.StopAsync(info.Id, TestContext.Current.CancellationToken);

        var received = Assert.Single(runtime.Requests);
        Assert.Equal("claude-sonnet-5.5", received.Model);
        Assert.Equal("squad", received.Agent);
    }

    [Fact]
    public async Task NoModelMeansTheRuntimesDefault()
    {
        var runtime = new RecordingRuntime("hang", modelSelection: false);
        var manager = Create(runtime);

        var info = await manager.StartAsync(Request(), TestContext.Current.CancellationToken);
        await manager.StopAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Null(Assert.Single(runtime.Requests).Model);
        Assert.Null(_root.Journal.Read(info.Id).Header.Model);
    }

    [Fact]
    public async Task ARequestedModelIsRecordedOnTheSessionAndInTheJournalHeader()
    {
        // Ripley on #214: the runtime was given the model, but Session.Model stayed null, so the journal
        // header (and the Info tab that reads it) said "runtime's default".
        var runtime = new RecordingRuntime("hang", modelSelection: true);
        var manager = Create(runtime);

        var info = await manager.StartAsync(Request() with { Model = "claude-sonnet-5.5" }, TestContext.Current.CancellationToken);
        await manager.StopAsync(info.Id, TestContext.Current.CancellationToken);

        Assert.Equal("claude-sonnet-5.5", Assert.Single(runtime.Requests).Model);
        Assert.Equal("claude-sonnet-5.5", _root.Journal.Read(info.Id).Header.Model);
    }

    [Theory]
    [MemberData(nameof(Workbench.Tests.SquadContext.InvalidNames.Clr), MemberType = typeof(Workbench.Tests.SquadContext.InvalidNames))]
    [Trait("Security", "SEC-11")]
    [Trait("Security", "SEC-02")]
    public void StartSessionRequestRefusesAnInvalidModel(string name)
    {
        var refused = Assert.Throws<ArgumentException>(() => Request() with { Model = name });

        Assert.Equal(nameof(StartSessionRequest.Model), refused.ParamName);
        if (name.Trim().Length >= 3)
        {
            Assert.DoesNotContain(name, refused.Message, StringComparison.Ordinal);
        }
    }

    private IReadOnlyList<Workbench.Core.Journal.ProcessRecord> Recorded(SessionId id) =>
        _root.Processes.Read(id)?.Processes ?? [];

    private SessionManager Create(string scenario, int limit = 4) =>
        Create(new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time), limit);

    private SessionManager Create(ISessionRuntime runtime, int limit = 4)
    {
        var manager = new SessionManager(
            runtime,
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            new FakeApprovalBroker(),
            limit,
            _time);
        _managers.Add(manager);
        return manager;
    }

    private sealed class ThrowingRuntime : ISessionRuntime
    {
        public RuntimeCapabilities Capabilities => new();

        public Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("no runtime");
    }

    private sealed class BlockingRuntime : ISessionRuntime
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public RuntimeCapabilities Capabilities => new();

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException("unreachable");
        }
    }

    /// <summary>Records every start request, then plays a fake scenario with or without model selection.</summary>
    private sealed class RecordingRuntime(string scenario, bool modelSelection) : ISessionRuntime
    {
        private readonly FakeSessionRuntime _inner = new(
            ScenarioCatalog.Load(scenario),
            capabilities: FakeSessionRuntime.DefaultCapabilities(ScenarioCatalog.Load(scenario)) with { ModelSelection = modelSelection });

        public List<SessionStartRequest> Requests { get; } = [];

        public RuntimeCapabilities Capabilities => _inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            return await ((ISessionRuntime)_inner).StartAsync(request, ct);
        }
    }
}

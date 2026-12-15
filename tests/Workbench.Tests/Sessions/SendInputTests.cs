using Workbench.Core.Approvals;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-038: a session that finished its turn moves to AwaitingInput; follow-up input is accepted only
/// then, is recorded in the transcript and journal in order, and moves the session back to Running.
/// </summary>
public sealed class SendInputTests : IDisposable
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

    private static StartSessionRequest StartRequest() =>
        new() { WorkingDirectory = Path.GetTempPath(), Prompt = "do it" };

    private SessionManager Create(string scenario, IApprovalBroker? broker = null)
    {
        var manager = new SessionManager(
            new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time),
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            broker ?? new DenyAllApprovalBroker(),
            4,
            _time);
        _managers.Add(manager);
        return manager;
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

    private static async Task WaitForAsync(SessionManager manager, SessionId id, SessionStatus status)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (manager.Find(id)!.Status != status)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public async Task AScenarioGoesRunningAwaitingInputRunningAndCompletes()
    {
        var manager = Create("awaiting-input");
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingInput);
        Assert.True(manager.Find(info.Id)!.NeedsYou);

        PlayThrough();
        var result = await manager.SendAsync(info.Id, "Add tests for the parser", Ct);
        var ended = await manager.WaitForEndAsync(info.Id, Ct);

        Assert.True(result.Sent);
        Assert.Null(result.Reason);
        Assert.Equal(SessionStatus.Completed, ended.Status);
        Assert.Equal(
            [SessionStatus.Running, SessionStatus.AwaitingInput, SessionStatus.Running, SessionStatus.Completed],
            _root.Journal.Read(info.Id).StateChanges.Select(change => change.To));
    }

    [Fact]
    public async Task TheUserMessageIsInTheTranscriptAndJournalBetweenTheTurnsInOrder()
    {
        var manager = Create("awaiting-input");
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingInput);

        PlayThrough();
        await manager.SendAsync(info.Id, "Add tests for the parser", Ct);
        await manager.WaitForEndAsync(info.Id, Ct);

        foreach (var entries in new[] { manager.Transcript(info.Id)!, _root.Journal.Read(info.Id).Entries })
        {
            var texts = entries.Where(entry => entry.Kind is TranscriptEntryKind.User or TranscriptEntryKind.Assistant).Select(entry => (entry.Kind, entry.Text)).ToList();
            var at = texts.IndexOf((TranscriptEntryKind.User, "Add tests for the parser"));
            Assert.True(at > 0, "the user message is missing");
            Assert.Equal((TranscriptEntryKind.Assistant, "What should I work on?"), texts[at - 1]);
            Assert.Equal((TranscriptEntryKind.Assistant, "Adding the tests now."), texts[at + 1]);
            Assert.Equal(entries.Select(entry => entry.Sequence).Order(), entries.Select(entry => entry.Sequence));
        }
    }

    [Fact]
    public async Task InputWhileTheSessionIsNotAwaitingInputIsRefusedWithAReasonAndRecordsNothing()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("one-approval", broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingApproval);
        var before = manager.Transcript(info.Id)!.Count;

        var result = await manager.SendAsync(info.Id, "hello", Ct);

        Assert.False(result.Sent);
        Assert.Contains("approval", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, manager.Transcript(info.Id)!.Count);
        Assert.DoesNotContain(manager.Transcript(info.Id)!, entry => entry.Text == "hello");
        Assert.Equal(SessionStatus.AwaitingApproval, manager.Find(info.Id)!.Status);

        broker.Decide(broker.Pending[0].Id, ApprovalDecision.Deny);
        await manager.WaitForEndAsync(info.Id, Ct);
        var ended = await manager.SendAsync(info.Id, "late", Ct);
        Assert.False(ended.Sent);
        Assert.Contains("Completed", ended.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n\t")]
    public async Task EmptyInputIsRefusedEvenWhileAwaitingInput(string input)
    {
        var manager = Create("awaiting-input");
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingInput);

        var result = await manager.SendAsync(info.Id, input, Ct);

        Assert.False(result.Sent);
        Assert.NotEmpty(result.Reason!);
        Assert.Equal(SessionStatus.AwaitingInput, manager.Find(info.Id)!.Status);
    }

    [Fact]
    public async Task TwoSendsAtOnceAcceptExactlyOne()
    {
        var manager = Create("awaiting-input");
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingInput);
        PlayThrough();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Task.Run(() => manager.SendAsync(info.Id, $"input {i}", Ct), Ct)));
        await manager.WaitForEndAsync(info.Id, Ct);

        Assert.Equal(1, results.Count(result => result.Sent));
        Assert.Equal(1, manager.Transcript(info.Id)!.Count(entry => entry.Text.StartsWith("input ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnUnknownSessionIsAnError() =>
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Create("awaiting-input").SendAsync(SessionId.New(), "x", Ct));

    [Fact]
    public async Task SecretsInTheUserMessageAreRedactedInTheTranscriptAndJournal()
    {
        var manager = Create("awaiting-input");
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForAsync(manager, info.Id, SessionStatus.AwaitingInput);
        PlayThrough();

        await manager.SendAsync(info.Id, "use ghp_abcdefghijklmnopqrstuvwxyz0123456789 please", Ct);
        await manager.WaitForEndAsync(info.Id, Ct);

        Assert.DoesNotContain(manager.Transcript(info.Id)!, entry => entry.Text.Contains("ghp_abcdefghijklmnopqrstuvwxyz0123456789", StringComparison.Ordinal));
        Assert.DoesNotContain(_root.Journal.Read(info.Id).Entries, entry => entry.Text.Contains("ghp_abcdefghijklmnopqrstuvwxyz0123456789", StringComparison.Ordinal));
    }
}

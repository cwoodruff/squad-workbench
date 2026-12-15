using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-025: runtime events become ordered transcript entries (no gaps), the buffer stays under its
/// cap while the journal keeps everything, and an event nobody knows is a system entry.
/// </summary>
public sealed class TranscriptRecorderTests : IDisposable
{
    private readonly JournalTestRoot _root = new();

    private readonly ManualTimeProvider _time = new();

    private readonly Session _session;

    private readonly ISessionJournalWriter _writer;

    private long _runtimeSequence;

    public TranscriptRecorderTests()
    {
        _session = new Session(SessionId.New(), "/work/project", "Fix the build", _time);
        _writer = _root.Journal.Create(JournalTestRoot.Header(_session.Id));
        _session.TransitionTo(SessionStatus.Running);
    }

    public void Dispose()
    {
        _writer.Dispose();
        _root.Dispose();
    }

    private static T WithCommon<T>(T runtimeEvent, long sequence)
        where T : RuntimeEvent =>
        runtimeEvent with { Sequence = sequence, Timestamp = JournalTestRoot.T0.AddSeconds(sequence) };

    private TranscriptRecorder NewRecorder(TranscriptRecorderOptions? options = null) => new(_session, _writer, options);

    private AssistantText Text(string messageId, string text, bool isFinal, RuntimeMember? member = null) =>
        WithCommon(new AssistantText { Sequence = 0, Timestamp = default, MessageId = messageId, Text = text, IsFinal = isFinal, Member = member }, _runtimeSequence++);

    private SessionJournal Journal() => _root.Journal.Read(_session.Id);

    [Fact]
    public void EntriesArriveInOrderWithNoGapUnderAFastStream()
    {
        var recorder = NewRecorder(new TranscriptRecorderOptions { MaxBufferedEntries = 100_000 });

        for (var i = 0; i < 2_000; i++)
        {
            recorder.Apply(i % 2 == 0
                ? WithCommon(new ToolCallStarted { Sequence = 0, Timestamp = default, ToolCallId = $"c{i}", ToolName = "shell" }, i)
                : Text($"m{i}", $"text {i}", isFinal: true));
        }

        var snapshot = recorder.Snapshot();
        var journaled = Journal().Entries;

        Assert.Equal(Enumerable.Range(0, 2_000).Select(i => (long)i), snapshot.Select(entry => entry.Sequence));
        Assert.Equal(snapshot.Select(entry => entry.Sequence), journaled.Select(entry => entry.Sequence));
        Assert.Equal(2_000, recorder.EntryCount);
    }

    [Fact]
    public void FiftyThousandEntriesStayUnderTheBufferCapAndAreAllInTheJournal()
    {
        var recorder = NewRecorder(new TranscriptRecorderOptions { MaxBufferedEntries = 500, MaxBufferedCharacters = 100_000 });
        var text = new string('x', 100);

        for (var i = 0; i < 50_000; i++)
        {
            recorder.Apply(Text($"m{i}", text, isFinal: true));
            Assert.True(recorder.Snapshot().Count <= 500);
        }

        var snapshot = recorder.Snapshot();
        Assert.Equal(500, snapshot.Count);
        Assert.True(snapshot.Sum(entry => (long)entry.Text.Length) <= 100_000);
        Assert.Equal(49_500, snapshot[0].Sequence);
        Assert.Equal(49_999, snapshot[^1].Sequence);
        Assert.Equal(49_500, recorder.DroppedFromBuffer);
        Assert.Equal(50_000, Journal().Entries.Count);
    }

    [Fact]
    public void TheCharacterCapAlsoBoundsTheBufferAndKeepsTheNewestEntry()
    {
        var recorder = NewRecorder(new TranscriptRecorderOptions { MaxBufferedEntries = 1_000, MaxBufferedCharacters = 250 });

        for (var i = 0; i < 10; i++)
        {
            recorder.Apply(Text($"m{i}", new string('y', 100), isFinal: true));
        }

        var snapshot = recorder.Snapshot();
        Assert.Equal(2, snapshot.Count);
        Assert.Equal(9, snapshot[^1].Sequence);
    }

    [Fact]
    public void AnUnknownEventTypeBecomesASystemEntryAndTheSessionKeepsRunning()
    {
        var recorder = NewRecorder();

        var made = recorder.Apply(WithCommon(new FutureEvent { Sequence = 0, Timestamp = default }, 7));
        recorder.Apply(Text("m1", "still here", isFinal: true));

        Assert.Equal(SessionStatus.Running, _session.Status);
        var entry = Assert.Single(made);
        Assert.Equal(TranscriptEntryKind.System, entry.Kind);
        Assert.Contains("FutureEvent", entry.Text, StringComparison.Ordinal);
        Assert.Equal([0L, 1L], Journal().Entries.Select(e => e.Sequence));
    }

    [Fact]
    public void AStreamedMessageKeepsItsSequenceAndIsJournaledOnceWithItsFinalText()
    {
        var recorder = NewRecorder();

        recorder.Apply(Text("m1", "Hel", isFinal: false));
        recorder.Apply(WithCommon(new ToolCallStarted { Sequence = 0, Timestamp = default, ToolCallId = "c1", ToolName = "shell" }, 50));
        recorder.Apply(Text("m1", "Hello", isFinal: false));
        recorder.Apply(Text("m1", "Hello there", isFinal: true));

        var snapshot = recorder.Snapshot();
        var journaled = Journal().Entries;

        Assert.Equal([0L, 1L], snapshot.Select(e => e.Sequence));
        Assert.Equal("Hello there", snapshot[0].Text);
        Assert.Equal([1L, 0L], journaled.Select(e => e.Sequence));
        Assert.Equal("Hello there", journaled.Single(e => e.Sequence == 0).Text);
    }

    [Fact]
    public void AStreamedMessageThatNeverFinishesIsJournaledWhenTheSessionEnds()
    {
        var recorder = NewRecorder();

        recorder.Apply(Text("m1", "half a thou", isFinal: false));
        recorder.Apply(WithCommon(new SessionCompleted { Sequence = 0, Timestamp = default }, 9));

        Assert.Equal(SessionStatus.Completed, _session.Status);
        Assert.Equal("half a thou", Assert.Single(Journal().Entries).Text);
        Assert.Equal(SessionStatus.Completed, Journal().LastStatus);
    }

    [Fact]
    public void SecretsAreRedactedBeforeTheyAreStoredOrJournaled()
    {
        var recorder = NewRecorder();

        recorder.Apply(Text("m1", "token ghp_abcdefghijklmnopqrstuvwxyz0123456789AB here", isFinal: true));

        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789AB", recorder.Snapshot()[0].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789AB", Journal().Entries[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongTextIsCutAndMarked()
    {
        var recorder = NewRecorder(new TranscriptRecorderOptions { MaxEntryCharacters = 50 });

        recorder.Apply(Text("m1", new string('z', 500), isFinal: true));

        Assert.EndsWith("[truncated]", recorder.Snapshot()[0].Text, StringComparison.Ordinal);
        Assert.True(recorder.Snapshot()[0].Text.Length < 70);
    }

    [Fact]
    public void ApprovalsMoveTheSessionThroughAwaitingApprovalAndBackAndAreJournaled()
    {
        var recorder = NewRecorder();
        var approval = ApprovalId.New();

        recorder.Apply(WithCommon(new PermissionRequested { Sequence = 0, Timestamp = default, ApprovalId = approval, Kind = PermissionKind.Shell, ToolCallId = "c1" }, 1));
        Assert.Equal(SessionStatus.AwaitingApproval, _session.Status);
        Assert.Equal(1, _session.PendingApprovalCount);

        recorder.Apply(WithCommon(new PermissionResolved { Sequence = 0, Timestamp = default, ApprovalId = approval, Outcome = ApprovalState.Allowed }, 2));

        Assert.Equal(SessionStatus.Running, _session.Status);
        Assert.Equal(0, _session.PendingApprovalCount);
        Assert.Equal([SessionStatus.AwaitingApproval, SessionStatus.Running], Journal().StateChanges.Select(change => change.To));
    }

    [Fact]
    public void ASessionFailedEventFailsTheSessionWithTheMatchingExitReason()
    {
        var recorder = NewRecorder();

        recorder.Apply(WithCommon(new SessionFailed { Sequence = 0, Timestamp = default, Reason = "boom" }, 1));

        Assert.Equal(SessionStatus.Failed, _session.Status);
        Assert.Equal(ExitReason.RuntimeFailed, _session.ExitReason);
        Assert.Contains("boom", Journal().Entries[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEventStreamThatThrowsFailsTheSessionAndIsNotRethrown()
    {
        var recorder = NewRecorder();

        await recorder.PumpAsync(Throwing(), TestContext.Current.CancellationToken);

        Assert.Equal(SessionStatus.Failed, _session.Status);
        Assert.Equal(2, recorder.EntryCount);
    }

    [Fact]
    public async Task PumpAppliesEveryEventOfAFastScriptedStreamInOrder()
    {
        var recorder = NewRecorder();

        await recorder.PumpAsync(Many(1_000), TestContext.Current.CancellationToken);

        Assert.Equal(1_000, recorder.EntryCount);
        Assert.Equal(Enumerable.Range(0, 1_000).Select(i => (long)i), Journal().Entries.Select(entry => entry.Sequence));
    }

    private static async IAsyncEnumerable<RuntimeEvent> Throwing()
    {
        await Task.Yield();
        yield return WithCommon(new SessionNotice { Sequence = 0, Timestamp = default, Kind = SessionNoticeKind.Info }, 0);
        throw new InvalidOperationException("stream broke");
    }

    private static async IAsyncEnumerable<RuntimeEvent> Many(int count)
    {
        await Task.Yield();
        for (var i = 0; i < count; i++)
        {
            yield return WithCommon(new SessionNotice { Sequence = 0, Timestamp = default, Kind = SessionNoticeKind.Info, Detail = $"n{i}" }, i);
        }
    }

    private sealed record FutureEvent : RuntimeEvent;
}

using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-058: transcript entries are marked with the member whose dispatch produced them, where the
/// runtime has named that dispatch, and dispatch entries carry the dispatch for the strip.
/// </summary>
[Trait("Category", "WB-058")]
public sealed class TranscriptMemberMarkingTests : IDisposable
{
    private readonly JournalTestRoot _root = new();
    private readonly Session _session;
    private readonly ISessionJournalWriter _writer;
    private readonly TranscriptRecorder _recorder;
    private long _sequence;

    public TranscriptMemberMarkingTests()
    {
        _session = new Session(SessionId.New(), "/work/project", "Fix the build", new ManualTimeProvider());
        _writer = _root.Journal.Create(JournalTestRoot.Header(_session.Id));
        _session.TransitionTo(SessionStatus.Running);
        _recorder = new TranscriptRecorder(_session, _writer);
    }

    public void Dispose()
    {
        _writer.Dispose();
        _root.Dispose();
    }

    private TranscriptEntry One(RuntimeEvent runtimeEvent) =>
        Assert.Single(_recorder.Apply(runtimeEvent with { Sequence = ++_sequence, Timestamp = JournalTestRoot.T0.AddSeconds(_sequence) }));

    private static ToolCallStarted Bash(string id, RuntimeMember? member) =>
        new() { Sequence = 0, Timestamp = default, ToolCallId = id, ToolName = "bash", Arguments = "echo", Member = member };

    private static MemberDispatchStarted Started(string agentId, string? name, string? task = "Run one shell command") =>
        new()
        {
            Sequence = 0,
            Timestamp = default,
            Member = new RuntimeMember(agentId, null),
            ToolCallId = "task-" + agentId,
            Dispatched = new RuntimeMember("general-purpose", name),
            Description = task,
        };

    [Fact]
    public void AMemberEventIsMarkedWithTheNameItsDispatchStartGave()
    {
        One(Started("a1", "ash"));

        Assert.Equal("ash", One(Bash("t1", new RuntimeMember("a1", null))).MemberName);
        Assert.Equal("ash", One(new AssistantText { Sequence = 0, Timestamp = default, MessageId = "m1", Text = "DONE", IsFinal = true, Member = new RuntimeMember("a1", null) }).MemberName);
    }

    [Fact]
    public void ANameTheEventCarriesItselfWins()
    {
        One(Started("a1", "ash"));

        Assert.Equal("Ash", One(Bash("t1", new RuntimeMember("a1", "Ash"))).MemberName);
    }

    [Fact]
    public void AMemberEventBeforeItsDispatchIsNamedIsNotMarked()
    {
        Assert.Null(One(Bash("t1", new RuntimeMember("a9", null))).MemberName);
    }

    [Fact]
    public void AMemberEventIsNotMarkedWithAnotherDispatchsName()
    {
        One(Started("a1", "ash"));

        Assert.Null(One(Bash("t1", new RuntimeMember("a2", null))).MemberName);
    }

    [Fact]
    public void ACoordinatorEventIsNotMarked()
    {
        One(Started("a1", "ash"));

        Assert.Null(One(Bash("t1", null)).MemberName);
    }

    [Fact]
    public void DispatchEntriesCarryTheDispatchAndAreNotMarkedThemselves()
    {
        var start = One(Started("a1", "ash", "Run one shell command"));
        var end = One(new MemberDispatchFinished
        {
            Sequence = 0,
            Timestamp = default,
            Member = new RuntimeMember("a1", null),
            ToolCallId = "task-a1",
            Dispatched = new RuntimeMember("general-purpose", "ash"),
            Outcome = MemberDispatchOutcome.Finished,
        });
        var failed = One(new MemberDispatchFinished
        {
            Sequence = 0,
            Timestamp = default,
            Member = new RuntimeMember("a2", null),
            ToolCallId = "task-a2",
            Dispatched = new RuntimeMember("general-purpose", "dallas"),
            Outcome = MemberDispatchOutcome.Failed,
            Error = "boom",
        });

        Assert.Equal(new TranscriptDispatch(TranscriptDispatchPhase.Started, "ash", "Run one shell command"), start.Dispatch);
        Assert.Equal("task-a1", start.ToolCallId);
        Assert.Null(start.MemberName);
        Assert.Equal(new TranscriptDispatch(TranscriptDispatchPhase.Finished, "ash", null), end.Dispatch);
        Assert.Equal(new TranscriptDispatch(TranscriptDispatchPhase.Failed, "dallas", null), failed.Dispatch);
        Assert.Null(One(Bash("t1", null)).Dispatch);
    }

    [Fact]
    public void TheDispatchsNameAndTaskAreRedactedAndBoundedLikeEntryText()
    {
        var options = new TranscriptRecorderOptions();
        var secret = "ghp_" + new string('A', 36);
        var entry = One(Started("a1", "ash " + secret, new string('x', options.MaxEntryCharacters + 50)));

        Assert.DoesNotContain(secret, entry.Dispatch!.MemberName, StringComparison.Ordinal);
        Assert.True(entry.Dispatch.Task!.Length <= options.MaxEntryCharacters + " [truncated]".Length);
    }

    private const string Secret = "ghp_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private SessionJournal Journal() => _root.Journal.Read(_session.Id);

    [Fact]
    public void ASecretInTheMembersNameIsNotInTheMarkOrTheJournal()
    {
        One(Started("a1", "ash " + Secret));

        var fromDispatch = One(Bash("t1", new RuntimeMember("a1", null)));
        var fromEvent = One(Bash("t2", new RuntimeMember("a2", "dallas " + Secret)));

        Assert.StartsWith("ash ", fromDispatch.MemberName, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, fromDispatch.MemberName, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, fromEvent.MemberName, StringComparison.Ordinal);
        var journaled = Journal().Entries.Where(entry => entry.ToolCallId is "t1" or "t2").ToList();
        Assert.Equal(2, journaled.Count);
        Assert.All(journaled, entry => Assert.DoesNotContain(Secret, entry.MemberName, StringComparison.Ordinal));
        using var raw = new StreamReader(new FileStream(_writer.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        Assert.DoesNotContain(Secret, raw.ReadToEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheMembersNameIsBoundedLikeEntryText()
    {
        var limit = new TranscriptRecorderOptions().MaxEntryCharacters + " [truncated]".Length;
        One(Started("a1", "ash" + new string('x', limit + 5_000)));

        var entry = One(Bash("t1", new RuntimeMember("a1", null)));

        Assert.StartsWith("ash", entry.MemberName, StringComparison.Ordinal);
        Assert.True(entry.MemberName!.Length <= limit);
        Assert.True(Assert.Single(Journal().Entries, journaled => journaled.ToolCallId == "t1").MemberName!.Length <= limit);
    }

    [Fact]
    public async Task ANameLargerThanAJournalRecordDoesNotFailTheSession()
    {
        var name = new string('x', JournalFormat.MaxRecordBytes + 100_000);

        await _recorder.PumpAsync(Events(Started("a1", name), Bash("t1", new RuntimeMember("a1", null))), TestContext.Current.CancellationToken);

        // Redaction may time out on a name this long and fail closed to a short notice; either way
        // the mark is bounded and the entry is journaled.
        Assert.Equal(SessionStatus.Running, _session.Status);
        var journaled = Assert.Single(Journal().Entries, entry => entry.ToolCallId == "t1");
        Assert.True(journaled.MemberName!.Length <= new TranscriptRecorderOptions().MaxEntryCharacters + " [truncated]".Length);
    }

    [Fact]
    public void ANameThatStillOverflowsAJournalRecordIsCutThere()
    {
        // A cap above the record limit, so only the journal's own fallback stands between the name and a throw.
        // Each control character is written as a six-byte JSON escape, so a name short enough to redact
        // quickly (no redaction timeout under load) still overflows a record.
        var id = SessionId.New();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));
        var session = new Session(id, "/work/project", "Fix the build", new ManualTimeProvider());
        session.TransitionTo(SessionStatus.Running);
        var recorder = new TranscriptRecorder(session, writer, new TranscriptRecorderOptions { MaxEntryCharacters = 2 * JournalFormat.MaxRecordBytes });
        recorder.Apply(Started("a1", "ash") with { Sequence = 1, Timestamp = JournalTestRoot.T0 });

        var length = (JournalFormat.MaxRecordBytes / 6) + 30_000;
        var entry = Assert.Single(recorder.Apply(Bash("t1", new RuntimeMember("a1", new string('\u0001', length))) with { Sequence = 2, Timestamp = JournalTestRoot.T0 }));

        Assert.Equal(length, entry.MemberName!.Length);
        var journaled = Assert.Single(_root.Journal.Read(id).Entries, e => e.ToolCallId == "t1");
        Assert.EndsWith(" [truncated]", journaled.MemberName, StringComparison.Ordinal);
        Assert.True(journaled.MemberName!.Length < JournalFormat.MaxRecordBytes / 2);
    }

    private async IAsyncEnumerable<RuntimeEvent> Events(params RuntimeEvent[] events)
    {
        foreach (var runtimeEvent in events)
        {
            await Task.Yield();
            yield return runtimeEvent with { Sequence = ++_sequence, Timestamp = JournalTestRoot.T0.AddSeconds(_sequence) };
        }
    }
}

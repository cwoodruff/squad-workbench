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
}

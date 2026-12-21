using Workbench.Core.Sessions;

namespace Workbench.Tests.Sessions;

/// <summary>WB-058: who is working, from dispatch entries. Each fail-closed branch has its own test.</summary>
[Trait("Category", "WB-058")]
public sealed class ActiveMembersTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 13, 4, 38, 0, TimeSpan.Zero);

    private static TranscriptEntry Dispatch(long sequence, string? toolCallId, TranscriptDispatchPhase phase, string? name = "ash", string? task = "t") =>
        new(sequence, T0.AddSeconds(sequence), TranscriptEntryKind.MemberDispatch, "text", toolCallId: toolCallId)
        {
            Dispatch = new TranscriptDispatch(phase, name, task),
        };

    [Fact]
    public void AStartAddsTheMemberAndItsEndRemovesIt()
    {
        var active = new ActiveMembers();

        Assert.True(active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started, "ash", "Run one shell command")));
        var member = Assert.Single(active.Working);
        Assert.Equal(new ActiveMember("d1", "ash", "Run one shell command", T0), member);

        Assert.True(active.Apply(Dispatch(1, "d1", TranscriptDispatchPhase.Finished)));
        Assert.Empty(active.Working);
    }

    private static TranscriptEntry Result(long sequence, string? toolCallId, string? memberName = null) =>
        new(sequence, T0.AddSeconds(sequence), TranscriptEntryKind.ToolResult, "Succeeded", memberName, toolCallId);

    [Fact]
    public void TheResultOfTheCallThatMadeTheDispatchEndsTheMember()
    {
        var active = new ActiveMembers();
        active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started));

        Assert.True(active.Apply(Result(1, "d1")));
        Assert.Empty(active.Working);
        Assert.False(active.Apply(Dispatch(2, "d1", TranscriptDispatchPhase.Finished)));
    }

    [Fact]
    public void AToolResultOnlyEndsItsOwnDispatch()
    {
        var active = new ActiveMembers();
        active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started));

        Assert.False(active.Apply(Result(1, "t9", "ash")));
        Assert.False(active.Apply(Result(2, null)));
        Assert.False(active.Apply(new TranscriptEntry(3, T0, TranscriptEntryKind.ToolCall, "task", toolCallId: "d1")));
        Assert.Equal("d1", Assert.Single(active.Working).ToolCallId);
    }

    [Fact]
    public void AFailedEndRemovesTheMemberToo()
    {
        var active = new ActiveMembers();
        active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started));

        Assert.True(active.Apply(Dispatch(1, "d1", TranscriptDispatchPhase.Failed)));
        Assert.Empty(active.Working);
    }

    [Fact]
    public void AStartWithNoToolCallIdIsNeverTracked()
    {
        var active = new ActiveMembers();

        Assert.False(active.Apply(Dispatch(0, null, TranscriptDispatchPhase.Started)));
        Assert.Empty(active.Working);
    }

    [Fact]
    public void AnEndOnlyRemovesItsOwnDispatch()
    {
        var active = new ActiveMembers();
        active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started, "ash"));

        Assert.False(active.Apply(Dispatch(1, "d2", TranscriptDispatchPhase.Finished, "ash")));
        Assert.False(active.Apply(Dispatch(2, null, TranscriptDispatchPhase.Finished, "ash")));
        Assert.Equal("d1", Assert.Single(active.Working).ToolCallId);
    }

    [Fact]
    public void EntriesWithoutADispatchAreIgnored()
    {
        var active = new ActiveMembers();

        // A dispatch entry from a runtime with no attribution carries no dispatch record.
        Assert.False(active.Apply(new TranscriptEntry(0, T0, TranscriptEntryKind.MemberDispatch, "Dispatch started.", toolCallId: "d1")));

        // A dispatch record on another kind of entry is not a dispatch.
        Assert.False(active.Apply(new TranscriptEntry(1, T0, TranscriptEntryKind.ToolCall, "bash", "ash", "d2")
        {
            Dispatch = new TranscriptDispatch(TranscriptDispatchPhase.Started, "ash", null),
        }));
        Assert.Empty(active.Working);
    }

    [Fact]
    public void ARepeatedStartReplacesTheMemberInsteadOfAddingIt()
    {
        var active = new ActiveMembers();
        active.Apply(Dispatch(0, "d1", TranscriptDispatchPhase.Started, "ash", "first"));
        active.Apply(Dispatch(1, "d1", TranscriptDispatchPhase.Started, "ash", "second"));

        Assert.Equal("second", Assert.Single(active.Working).Task);
    }

    [Fact]
    public void PastCapacityAStartIsNotTrackedAndOverflowSaysSo()
    {
        var active = new ActiveMembers();
        for (var i = 0; i < ActiveMembers.Capacity; i++)
        {
            Assert.True(active.Apply(Dispatch(i, "d" + i, TranscriptDispatchPhase.Started)));
        }

        Assert.False(active.Overflowed);
        Assert.True(active.Apply(Dispatch(ActiveMembers.Capacity, "extra", TranscriptDispatchPhase.Started)));
        Assert.True(active.Overflowed);
        Assert.Equal(ActiveMembers.Capacity, active.Working.Count);
        Assert.DoesNotContain(active.Working, member => member.ToolCallId == "extra");
        Assert.False(active.Apply(Dispatch(ActiveMembers.Capacity + 1, "extra2", TranscriptDispatchPhase.Started)));
    }

    [Fact]
    public void ClearForgetsEveryoneAndTheOverflow()
    {
        var active = new ActiveMembers();
        Assert.False(active.Clear());
        for (var i = 0; i <= ActiveMembers.Capacity; i++)
        {
            active.Apply(Dispatch(i, "d" + i, TranscriptDispatchPhase.Started));
        }

        Assert.True(active.Clear());
        Assert.Empty(active.Working);
        Assert.False(active.Overflowed);
    }
}

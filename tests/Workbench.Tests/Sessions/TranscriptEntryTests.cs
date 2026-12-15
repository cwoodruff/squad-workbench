using Workbench.Core.Sessions;

namespace Workbench.Tests.Sessions;

/// <summary>WB-019: transcript entries carry the fields and kinds of spec 2.9.</summary>
public sealed class TranscriptEntryTests
{
    private static readonly DateTimeOffset Time = new(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void KindsAreExactlyThoseOfTheSpec()
    {
        Assert.Equal(
            ["User", "Assistant", "ToolCall", "ToolResult", "System", "MemberDispatch", "Approval"],
            Enum.GetNames<TranscriptEntryKind>());
    }

    [Theory]
    [InlineData(TranscriptEntryKind.User)]
    [InlineData(TranscriptEntryKind.Assistant)]
    [InlineData(TranscriptEntryKind.ToolCall)]
    [InlineData(TranscriptEntryKind.ToolResult)]
    [InlineData(TranscriptEntryKind.System)]
    [InlineData(TranscriptEntryKind.MemberDispatch)]
    public void EntryKeepsEveryField(TranscriptEntryKind kind)
    {
        var entry = new TranscriptEntry(3, Time, kind, "text", memberName: "Parker", toolCallId: "call-1");

        Assert.Equal(3, entry.Sequence);
        Assert.Equal(Time, entry.Time);
        Assert.Equal(kind, entry.Kind);
        Assert.Equal("text", entry.Text);
        Assert.Equal("Parker", entry.MemberName);
        Assert.Equal("call-1", entry.ToolCallId);
    }

    [Fact]
    public void MemberNameAndToolCallIdAreOptional()
    {
        var entry = new TranscriptEntry(0, Time, TranscriptEntryKind.User, string.Empty);

        Assert.Null(entry.MemberName);
        Assert.Null(entry.ToolCallId);
        Assert.Equal(string.Empty, entry.Text);
    }

    [Fact]
    public void ReplacingTheTextKeepsTheSequence()
    {
        var partial = new TranscriptEntry(7, Time, TranscriptEntryKind.Assistant, "Hel");

        var final = partial with { Text = "Hello" };

        Assert.Equal(7, final.Sequence);
        Assert.Equal("Hello", final.Text);
        Assert.NotEqual(partial, final);
    }

    [Fact]
    public void InvalidValuesAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TranscriptEntry(-1, Time, TranscriptEntryKind.User, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TranscriptEntry(0, Time, (TranscriptEntryKind)99, "x"));
        Assert.Throws<ArgumentNullException>(() => new TranscriptEntry(0, Time, TranscriptEntryKind.User, null!));

        var entry = new TranscriptEntry(0, Time, TranscriptEntryKind.User, "x");
        Assert.Throws<ArgumentNullException>(() => entry with { Text = null! });
    }
}

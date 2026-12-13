using System.Text;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Journal;

/// <summary>
/// Reading a journal back (WB-022): the format version is checked first, a truncated last line is
/// tolerated and dropped, and any other damage is reported with the line, never the content.
/// </summary>
public sealed class JournalReaderTests : IDisposable
{
    private const string Secret = "TRANSCRIPT-TEXT-THAT-MUST-NOT-LEAK";

    private readonly JournalTestRoot _root = new();

    public void Dispose() => _root.Dispose();

    /// <summary>
    /// A crash can stop the last write after any number of its bytes. Cut the last line at every
    /// byte, including inside a multi-byte character: each cut reads back without error, keeps
    /// every earlier record, drops only the cut one and reports the truncation.
    /// </summary>
    [Fact]
    public void ALastLineCutAtAnyByteReadsBackWithoutErrorAndLosesOnlyThatLine()
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 3, lastText: "last \"é☃\U0001F600\" entry");
        var full = File.ReadAllBytes(path);
        var lastLineStart = Array.LastIndexOf(full, (byte)'\n', full.Length - 2) + 1;

        for (var cut = lastLineStart + 1; cut < full.Length; cut++)
        {
            File.WriteAllBytes(path, full[..cut]);

            var journal = _root.Journal.Read(id);

            Assert.True(journal.TruncatedTail, $"cut at byte {cut}");
            Assert.Equal([0L, 1L], journal.Entries.Select(entry => entry.Sequence));
        }

        // The cut that leaves exactly the earlier lines is a clean file, not a truncation.
        File.WriteAllBytes(path, full[..lastLineStart]);
        var clean = _root.Journal.Read(id);
        Assert.False(clean.TruncatedTail);
        Assert.Equal(2, clean.Entries.Count);

        File.WriteAllBytes(path, full);
        Assert.Equal(3, _root.Journal.Read(id).Entries.Count);
    }

    [Fact]
    public void AJournalWithOnlyItsHeaderReadsBackEmpty()
    {
        var id = SessionId.New();
        using (_root.Journal.Create(JournalTestRoot.Header(id)))
        {
        }

        var journal = _root.Journal.Read(id);
        Assert.Empty(journal.Entries);
        Assert.Empty(journal.StateChanges);
        Assert.Null(journal.End);
        Assert.Equal(SessionStatus.Starting, journal.LastStatus);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    [InlineData(-1)]
    public void AnotherFormatVersionIsRefusedAsUnsupported(int version)
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 1);
        ReplaceInHeader(path, "\"version\":1,", $"\"version\":{version},");

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.UnsupportedVersion, exception.Problem);
        Assert.Equal(1, exception.LineNumber);
        Assert.Contains($"version {version}", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>A newer version may add header fields; the version is what is reported, not the unknown field.</summary>
    [Fact]
    public void ANewerVersionWithNewFieldsIsReportedAsUnsupported()
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 0);
        ReplaceInHeader(path, "\"version\":1,", "\"version\":2,\"newField\":true,");

        Assert.Equal(JournalProblem.UnsupportedVersion, Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id)).Problem);
    }

    [Theory]
    [InlineData("\"version\":1,", "")]
    [InlineData("\"version\":1,", "\"version\":\"1\",")]
    [InlineData("\"format\":\"squad-workbench.journal\"", "\"format\":\"something-else\"")]
    [InlineData("\"type\":\"header\"", "\"type\":\"entry\"")]
    public void AFileWithoutThisFormatsHeaderIsNotAJournal(string find, string replacement)
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 1);
        ReplaceInHeader(path, find, replacement);

        Assert.Equal(JournalProblem.NotAJournal, Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id)).Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"type\":\"header\",\"format\":\"squad-workbench.journal\",\"vers")]
    public void AFileWithoutACompleteHeaderLineIsNotAJournal(string content)
    {
        var id = SessionId.New();
        Directory.CreateDirectory(_root.Directories.Journal);
        File.WriteAllText(_root.Journal.PathOf(id), content);

        Assert.Equal(JournalProblem.NotAJournal, Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id)).Problem);
    }

    [Fact]
    public void AHeaderForAnotherSessionIsCorrupt()
    {
        var id = SessionId.New();
        var other = SessionId.New();
        var path = WriteJournal(id, entryCount: 0);
        ReplaceInHeader(path, id.Value.ToString("D"), other.Value.ToString("D"));

        Assert.Equal(JournalProblem.Corrupt, Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id)).Problem);
    }

    /// <summary>
    /// A crash can only cut the last line. A damaged complete line is something else, so it is an
    /// error that names the line; its content stays out of the message.
    /// </summary>
    [Theory]
    [InlineData("{\"type\":\"entry\",\"sequence\":5,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"Assistant\",\"text\":\"" + Secret)]
    [InlineData("{\"type\":\"entry\",\"sequence\":5,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"1\",\"text\":\"" + Secret + "\",\"memberName\":null,\"toolCallId\":null}")]
    [InlineData("{\"type\":\"entry\",\"sequence\":5,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"Assistant\",\"text\":\"" + Secret + "\",\"memberName\":null,\"toolCallId\":null,\"" + Secret + "\":1}")]
    [InlineData("{\"type\":\"entry\",\"sequence\":5,\"sequence\":6,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"Assistant\",\"text\":\"" + Secret + "\"}")]
    [InlineData("{\"type\":\"entry\",\"sequence\":-1,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"Assistant\",\"text\":\"" + Secret + "\"}")]
    [InlineData("{\"type\":\"entry\",\"sequence\":5,\"time\":\"yesterday\",\"kind\":\"Assistant\",\"text\":\"" + Secret + "\"}")]
    [InlineData("{\"type\":\"" + Secret + "\"}")]
    [InlineData("{\"type\":\"state\",\"from\":\"Stopped\",\"to\":\"Running\",\"at\":\"2026-12-13T09:30:00.0000000+00:00\",\"reason\":\"" + Secret + "\",\"exitReason\":null}")]
    [InlineData("{\"type\":\"end\",\"at\":\"2026-12-13T09:30:00.0000000+00:00\",\"status\":\"Completed\",\"exitReason\":\"StoppedByUser\"}")]
    [InlineData("")]
    [InlineData("[\"" + Secret + "\"]")]
    public void ADamagedCompleteLineIsCorruptAndItsContentIsNotInTheMessage(string damagedLine)
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 2);
        var lines = File.ReadAllLines(path).ToList();
        lines.Insert(2, damagedLine);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.Corrupt, exception.Problem);
        Assert.Equal(3, exception.LineNumber);
        Assert.DoesNotContain(Secret, exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.InnerException);
    }

    /// <summary>
    /// A line holds one record and ends right after it. Content after the record (garbage, a second
    /// record on the same line, which could be an end record, the CR of a CRLF line, or a space) is
    /// not something the writer produces, so the line is corrupt rather than read as its first record.
    /// </summary>
    [Theory]
    [InlineData(" trailing " + Secret)]
    [InlineData("{\"type\":\"entry\",\"sequence\":9,\"time\":\"2026-12-13T09:30:00.0000000+00:00\",\"kind\":\"Assistant\",\"text\":\"" + Secret + "\"}")]
    [InlineData("{\"type\":\"end\",\"at\":\"2026-12-13T09:30:00.0000000+00:00\",\"status\":\"Completed\",\"exitReason\":\"Completed\"}")]
    [InlineData("\r")]
    [InlineData(" ")]
    public void ContentAfterTheRecordOnALineIsCorrupt(string after)
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 3);
        var lines = File.ReadAllLines(path);
        lines[2] += after;
        File.WriteAllText(path, string.Join('\n', lines) + "\n");

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.Corrupt, exception.Problem);
        Assert.Equal(3, exception.LineNumber);
        Assert.DoesNotContain(Secret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AHeaderWithContentAfterItIsNotRead()
    {
        var id = SessionId.New();
        var path = WriteJournal(id, entryCount: 1);
        var lines = File.ReadAllLines(path);
        lines[0] += "\r";
        File.WriteAllText(path, string.Join('\n', lines) + "\n");

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));

        Assert.Equal(JournalProblem.Corrupt, exception.Problem);
        Assert.Equal(1, exception.LineNumber);
    }

    [Fact]
    public void ARecordAfterTheEndIsCorrupt()
    {
        var id = SessionId.New();
        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.Complete(new JournalEnd(JournalTestRoot.T0, SessionStatus.Completed, ExitReason.Completed));
        }

        var path = _root.Journal.PathOf(id);
        File.AppendAllText(path, Encoding.UTF8.GetString(JournalRecord.Entry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.System, "late"))));

        var exception = Assert.Throws<JournalFormatException>(() => _root.Journal.Read(id));
        Assert.Equal(JournalProblem.Corrupt, exception.Problem);
        Assert.Equal(3, exception.LineNumber);
    }

    [Fact]
    public void AMissingJournalIsFileNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => _root.Journal.Read(SessionId.New()));
    }

    [Fact]
    public void LongLinesSpanningManyReadChunksReadBackWhole()
    {
        var id = SessionId.New();
        var text = string.Concat(Enumerable.Repeat("0123456789é", 30_000));

        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.Assistant, text));
            writer.AppendEntry(new TranscriptEntry(1, JournalTestRoot.T0, TranscriptEntryKind.Assistant, "short"));
        }

        var journal = _root.Journal.Read(id);
        Assert.Equal(text, journal.Entries[0].Text);
        Assert.Equal("short", journal.Entries[1].Text);
    }

    private string WriteJournal(SessionId id, int entryCount, string? lastText = null)
    {
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));
        for (var sequence = 0; sequence < entryCount; sequence++)
        {
            var text = sequence == entryCount - 1 && lastText is not null ? lastText : $"entry {sequence}";
            writer.AppendEntry(new TranscriptEntry(sequence, JournalTestRoot.T0, TranscriptEntryKind.Assistant, text));
        }

        return writer.Path;
    }

    private static void ReplaceInHeader(string path, string find, string replacement)
    {
        var lines = File.ReadAllLines(path);
        Assert.Contains(find, lines[0], StringComparison.Ordinal);
        lines[0] = lines[0].Replace(find, replacement, StringComparison.Ordinal);
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
    }
}

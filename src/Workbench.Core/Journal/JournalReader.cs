using System.Buffers;
using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>A session journal read back from disk (FR-23).</summary>
/// <param name="Header">The header: what the session was.</param>
/// <param name="Entries">The transcript entries, in the order they were written.</param>
/// <param name="StateChanges">The state changes, in the order they were written.</param>
/// <param name="End">The end record, or null when the journal was not closed cleanly (a crash, or still running).</param>
/// <param name="TruncatedTail">
/// True when the last line had no line feed: a write that a crash cut short. That line is dropped;
/// it is the only record a crash can lose.
/// </param>
internal sealed record SessionJournal(
    JournalHeader Header,
    IReadOnlyList<TranscriptEntry> Entries,
    IReadOnlyList<SessionStatusChanged> StateChanges,
    JournalEnd? End,
    bool TruncatedTail)
{
    /// <summary>The state after the last recorded change; Starting when none was recorded.</summary>
    public SessionStatus LastStatus => StateChanges.Count == 0 ? SessionStatus.Starting : StateChanges[^1].To;
}

/// <summary>
/// Reads a session journal written by <see cref="JsonlSessionJournal"/>. It checks the format name
/// and version first, then reads every complete line strictly, and drops a last line that has no
/// line feed, which is what a crash in the middle of a write leaves.
/// </summary>
internal static class JournalReader
{
    private const byte LineFeed = (byte)'\n';
    private const int ChunkBytes = 64 * 1024;

    /// <summary>Reads the journal at <paramref name="path"/>, which belongs to session <paramref name="sessionId"/>.</summary>
    /// <exception cref="JournalFormatException">
    /// The file is not a journal, has another format version, or has a complete line that is not
    /// a valid record. A truncated last line is not an error.
    /// </exception>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static SessionJournal Read(string path, SessionId sessionId) =>
        Read(path, sessionId, JournalFormat.MaxJournalBytes);

    /// <summary>
    /// Reads the journal at <paramref name="path"/>, reading at most <paramref name="maxFileBytes"/>
    /// bytes. Only the limit tests pass another limit than <see cref="JournalFormat.MaxJournalBytes"/>.
    /// </summary>
    internal static SessionJournal Read(string path, SessionId sessionId, long maxFileBytes)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // A link, FIFO, device or a file over the limit is refused before anything is read.
        using var stream = JournalFiles.OpenRegularForRead(path, maxFileBytes);

        JournalHeader? header = null;
        var entries = new List<TranscriptEntry>();
        var changes = new List<SessionStatusChanged>();
        JournalEnd? end = null;

        var truncatedTail = ReadLines(stream, path, maxFileBytes, (line, lineNumber) =>
        {
            if (header is null)
            {
                header = JournalRecord.ReadHeader(line, path, sessionId);
                return;
            }

            if (end is not null)
            {
                throw JournalJson.Corrupt(path, lineNumber, "A record follows the end record.");
            }

            switch (JournalRecord.ReadBody(line, path, lineNumber, sessionId))
            {
                case TranscriptEntry entry:
                    entries.Add(entry);
                    break;
                case SessionStatusChanged change:
                    changes.Add(change);
                    break;
                case JournalEnd record:
                    end = record;
                    break;
            }
        });

        if (header is null)
        {
            // The writer renames the file into place only after the header is on disk, so a journal
            // without a complete header was not left by a crash.
            throw new JournalFormatException(path, 1, JournalProblem.NotAJournal, "The file has no complete header line.");
        }

        return new SessionJournal(header, entries, changes, end, truncatedTail);
    }

    /// <summary>
    /// Calls <paramref name="onLine"/> for every line that ends in a line feed, without the line
    /// feed, with its 1-based number. Returns true when bytes follow the last line feed: a line a
    /// crash cut short. A line longer than <see cref="JournalFormat.MaxRecordBytes"/>, complete or
    /// not, and a stream longer than <paramref name="maxFileBytes"/> are reported as
    /// <see cref="JournalProblem.TooLarge"/> as soon as the limit is passed, so at most
    /// <see cref="JournalFormat.MaxRecordBytes"/> bytes of a line are ever buffered.
    /// </summary>
    private static bool ReadLines(Stream stream, string path, long maxFileBytes, LineAction onLine)
    {
        var pending = new ArrayBufferWriter<byte>(ChunkBytes);
        var chunk = new byte[ChunkBytes];
        long lineNumber = 1;
        long total = 0;
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            total += read;
            if (total > maxFileBytes)
            {
                // The file grew past the limit after it was opened.
                throw new JournalFormatException(path, lineNumber, JournalProblem.TooLarge, $"The file is larger than {maxFileBytes} bytes.");
            }

            var span = chunk.AsSpan(0, read);
            int index;
            while ((index = span.IndexOf(LineFeed)) >= 0)
            {
                CheckLineLength(pending.WrittenCount + (long)index, path, lineNumber);
                if (pending.WrittenCount == 0)
                {
                    onLine(span[..index], lineNumber);
                }
                else
                {
                    pending.Write(span[..index]);
                    onLine(pending.WrittenSpan, lineNumber);
                    pending.ResetWrittenCount();
                }

                lineNumber++;
                span = span[(index + 1)..];
            }

            // No line feed yet: the line is already longer than this, before its end is seen.
            CheckLineLength(pending.WrittenCount + (long)span.Length, path, lineNumber);
            pending.Write(span);
        }

        return pending.WrittenCount > 0;
    }

    private static void CheckLineLength(long length, string path, long lineNumber)
    {
        if (length > JournalFormat.MaxRecordBytes)
        {
            throw new JournalFormatException(
                path,
                lineNumber,
                JournalProblem.TooLarge,
                $"The line is longer than {JournalFormat.MaxRecordBytes} bytes.");
        }
    }

    private delegate void LineAction(ReadOnlySpan<byte> line, long lineNumber);
}

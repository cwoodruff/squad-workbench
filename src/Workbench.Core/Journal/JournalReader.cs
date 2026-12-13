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
    public static SessionJournal Read(string path, SessionId sessionId)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        // ReadWrite and Delete sharing: a journal can be read while its session still writes it.
        using var stream = new FileStream(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Read,
                Share = FileShare.ReadWrite | FileShare.Delete,
                BufferSize = 0,
            });

        JournalHeader? header = null;
        var entries = new List<TranscriptEntry>();
        var changes = new List<SessionStatusChanged>();
        JournalEnd? end = null;
        long lineNumber = 0;

        var truncatedTail = ReadLines(stream, line =>
        {
            lineNumber++;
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
    /// feed. Returns true when bytes follow the last line feed: a line a crash cut short.
    /// </summary>
    private static bool ReadLines(Stream stream, LineAction onLine)
    {
        var pending = new ArrayBufferWriter<byte>(ChunkBytes);
        var chunk = new byte[ChunkBytes];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            var span = chunk.AsSpan(0, read);
            int index;
            while ((index = span.IndexOf(LineFeed)) >= 0)
            {
                if (pending.WrittenCount == 0)
                {
                    onLine(span[..index]);
                }
                else
                {
                    pending.Write(span[..index]);
                    onLine(pending.WrittenSpan);
                    pending.ResetWrittenCount();
                }

                span = span[(index + 1)..];
            }

            pending.Write(span);
        }

        return pending.WrittenCount > 0;
    }

    private delegate void LineAction(ReadOnlySpan<byte> line);
}

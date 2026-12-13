using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>
/// Appends to one session's journal. Each record is one line, written with a single unbuffered
/// write and flushed before the call returns, so a crash loses at most the record being written.
/// Thread-safe: concurrent appends are serialized and their lines never interleave.
/// </summary>
/// <remarks>
/// Only final transcript text is journaled: the caller (WB-025) appends an entry when its text is
/// complete, never a streaming partial (M1 design review, WB-022).
/// </remarks>
internal interface ISessionJournalWriter : IDisposable
{
    public SessionId SessionId { get; }

    /// <summary>The journal file.</summary>
    public string Path { get; }

    /// <summary>Appends a transcript entry.</summary>
    /// <exception cref="JournalRecordTooLargeException">
    /// The entry's record is larger than <see cref="JournalFormat.MaxRecordBytes"/>; nothing is written.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The journal has been completed or disposed.</exception>
    public void AppendEntry(TranscriptEntry entry);

    /// <summary>Appends a state change of this session.</summary>
    /// <exception cref="ArgumentException">The change belongs to another session.</exception>
    /// <exception cref="ObjectDisposedException">The journal has been completed or disposed.</exception>
    public void AppendState(SessionStatusChanged change);

    /// <summary>
    /// Appends the end record, flushes the file to disk and closes it. Disposing without completing
    /// closes the file with no end record, which reads back as a session that did not end cleanly.
    /// </summary>
    /// <exception cref="ArgumentException">The exit reason does not belong to the state.</exception>
    /// <exception cref="ObjectDisposedException">The journal has been completed or disposed.</exception>
    public void Complete(JournalEnd end);
}

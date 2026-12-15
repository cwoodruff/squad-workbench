using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>
/// The process records of the journal (FR-24, NFR-05): for each running session, the processes it
/// owns, in <c>&lt;Journal&gt;/&lt;sessionId&gt;.processes.json</c>. A record is written when a
/// session's processes start or change and deleted when the session exits cleanly, so after a
/// crash the records left on disk are exactly the sessions whose processes may still be running.
/// Thread-safe.
/// </summary>
internal interface IProcessRecordStore
{
    /// <summary>
    /// Replaces the session's record with <paramref name="processes"/>, atomically: a reader sees
    /// the previous record or this one, never a part. An empty list is still written: it means the
    /// session is running and owns no known process.
    /// </summary>
    /// <exception cref="JournalRecordTooLargeException">
    /// The record is larger than <see cref="ProcessRecordStore.MaxFileBytes"/>; nothing is written.
    /// </exception>
    public void Write(SessionId sessionId, IReadOnlyList<ProcessRecord> processes);

    /// <summary>
    /// Deletes the session's record, on a clean exit once its processes are known to have ended.
    /// Does nothing when there is none.
    /// </summary>
    public void Clear(SessionId sessionId);

    /// <summary>The session's current record, or null when there is none.</summary>
    /// <exception cref="JournalFormatException">
    /// The record is not of this format and version, is damaged, is not a regular file (a link,
    /// FIFO or device), or is larger than <see cref="ProcessRecordStore.MaxFileBytes"/>.
    /// </exception>
    public SessionProcessRecord? Read(SessionId sessionId);

    /// <summary>
    /// Every record left in the journal folder, for the crash recovery of WB-064. A file that cannot
    /// be read is reported, not thrown, so one bad file cannot hide the others.
    /// </summary>
    public ProcessRecordScan ReadAll();
}

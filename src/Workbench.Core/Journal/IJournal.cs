using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>
/// The session journals on disk (WB-022, FR-23): one JSON Lines file per session under
/// <see cref="Settings.IUserDirectories.Journal"/>. Thread-safe.
/// </summary>
internal interface IJournal
{
    /// <summary>The folder that holds the journals.</summary>
    public string Directory { get; }

    /// <summary>
    /// Creates the journal of a new session and returns its writer. The file appears only once its
    /// header is on disk, so a reader never sees a journal without one.
    /// </summary>
    /// <exception cref="IOException">The session already has a journal, or the file cannot be created.</exception>
    public ISessionJournalWriter Create(JournalHeader header);

    /// <summary>The sessions that have a journal, in no particular order. Other files are ignored.</summary>
    public IReadOnlyList<SessionId> ListSessions();

    /// <summary>Reads a session's journal. It may still be being written.</summary>
    /// <exception cref="JournalFormatException">
    /// The journal is not of this format and version, is damaged, is not a regular file (a link,
    /// FIFO or device), or is larger than the reader's limits.
    /// </exception>
    /// <exception cref="FileNotFoundException">The session has no journal.</exception>
    public SessionJournal Read(SessionId sessionId);
}

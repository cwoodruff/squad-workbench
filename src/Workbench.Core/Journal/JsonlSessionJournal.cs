using Workbench.Core.Sessions;
using Workbench.Core.Settings;

namespace Workbench.Core.Journal;

/// <summary>
/// The <see cref="IJournal"/> over <c>&lt;Journal&gt;/&lt;sessionId&gt;.jsonl</c> (spec 2.8). The
/// folder is 0700 and each file 0600 on Unix. Nothing is logged: a journal holds transcript text,
/// and an error names only the file and the line.
/// </summary>
internal sealed class JsonlSessionJournal : IJournal
{
    private readonly IUserDirectories _directories;

    public JsonlSessionJournal(IUserDirectories directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        _directories = directories;
    }

    public string Directory => _directories.Journal;

    public string PathOf(SessionId sessionId) => Path.Combine(Directory, JournalFormat.JournalFileName(sessionId));

    public ISessionJournalWriter Create(JournalHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        var path = PathOf(header.SessionId);

        JournalFiles.EnsureDirectory(Directory);

        // The header goes to a temporary file that is flushed to disk and then renamed into place,
        // so a journal file never exists without its complete header.
        JournalFiles.WriteAtomically(path, JournalRecord.Header(header), overwrite: false);

        var stream = new FileStream(
            path,
            new FileStreamOptions
            {
                Mode = FileMode.Open,
                Access = FileAccess.Write,
                Share = FileShare.Read | FileShare.Delete,
                BufferSize = 0,
            });
        stream.Seek(0, SeekOrigin.End);
        return new Writer(header.SessionId, path, stream);
    }

    public IReadOnlyList<SessionId> ListSessions()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return [];
        }

        return
        [
            .. System.IO.Directory.EnumerateFiles(Directory, "*" + JournalFormat.JournalExtension)
                .Select(Path.GetFileName)
                .Select(name => JournalFormat.TryParseFileName(name!, JournalFormat.JournalExtension, out var id) ? id : default)
                .Where(id => id.IsValid),
        ];
    }

    public SessionJournal Read(SessionId sessionId)
    {
        var path = PathOf(sessionId);
        try
        {
            return JournalReader.Read(path, sessionId);
        }
        catch (DirectoryNotFoundException exception)
        {
            throw new FileNotFoundException($"Session {sessionId} has no journal.", path, exception);
        }
    }

    private sealed class Writer(SessionId sessionId, string path, FileStream stream) : ISessionJournalWriter
    {
        private readonly Lock _gate = new();
        private FileStream? _stream = stream;

        public SessionId SessionId { get; } = sessionId;

        public string Path { get; } = path;

        public void AppendEntry(TranscriptEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Append(JournalRecord.Entry(entry));
        }

        public void AppendState(SessionStatusChanged change)
        {
            ArgumentNullException.ThrowIfNull(change);
            if (change.Id != SessionId)
            {
                throw new ArgumentException($"The state change belongs to session {change.Id}, not {SessionId}.", nameof(change));
            }

            Append(JournalRecord.State(change));
        }

        public void Complete(JournalEnd end)
        {
            ArgumentNullException.ThrowIfNull(end);
            if (!SessionStateMachine.IsTerminal(end.Status) || SessionStateMachine.TerminalStateOf(end.ExitReason) != end.Status)
            {
                throw new ArgumentException($"Exit reason {end.ExitReason} does not end a session in {end.Status}.", nameof(end));
            }

            var line = JournalRecord.End(end);
            lock (_gate)
            {
                var current = Open();
                current.Write(line);
                current.Flush(flushToDisk: true);
                current.Dispose();
                _stream = null;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                _stream?.Dispose();
                _stream = null;
            }
        }

        /// <summary>
        /// One unbuffered write of the whole line, then a flush, before returning: once this returns
        /// the record is with the operating system and survives a crash of this process. Disk-level
        /// durability (fsync) is paid once, in <see cref="Complete"/>.
        /// </summary>
        private void Append(byte[] line)
        {
            lock (_gate)
            {
                var current = Open();
                current.Write(line);
                current.Flush();
            }
        }

        private FileStream Open() => _stream ?? throw new ObjectDisposedException(Path, "The session journal is closed.");
    }
}

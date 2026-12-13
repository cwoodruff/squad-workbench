using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>
/// The on-disk layout and format versions of the journal (WB-022, spec 2.8). Both file kinds name
/// their format and version in their first record, and a reader refuses any other name or version.
/// </summary>
/// <remarks>
/// Layout, all under <see cref="Settings.IUserDirectories.Journal"/>:
/// <list type="bullet">
/// <item><description><c>&lt;sessionId&gt;.jsonl</c>: the session journal, JSON Lines, append-only.
/// The first line is the header.</description></item>
/// <item><description><c>&lt;sessionId&gt;.processes.json</c>: the session's process record,
/// rewritten atomically whenever its process set changes and deleted on a clean exit.</description></item>
/// </list>
/// <c>&lt;sessionId&gt;</c> is the session's GUID in the "D" format, lower case. A name that does not
/// parse back to the same GUID is not a journal file and is ignored.
/// </remarks>
internal static class JournalFormat
{
    /// <summary>The format name in a session journal's header.</summary>
    public const string Name = "squad-workbench.journal";

    /// <summary>The session journal format this build reads and writes.</summary>
    public const int Version = 1;

    /// <summary>The format name of a process record file.</summary>
    public const string ProcessRecordName = "squad-workbench.processes";

    /// <summary>The process record format this build reads and writes.</summary>
    public const int ProcessRecordVersion = 1;

    /// <summary>The session journal file extension.</summary>
    public const string JournalExtension = ".jsonl";

    /// <summary>The process record file suffix.</summary>
    public const string ProcessRecordSuffix = ".processes.json";

    /// <summary>
    /// The largest record a journal line may hold, in bytes of UTF-8 JSON, not counting its line
    /// feed. The writer refuses a larger record, and the reader reports a longer line as
    /// <see cref="JournalProblem.TooLarge"/> without buffering more of it than this.
    /// </summary>
    public const int MaxRecordBytes = 1024 * 1024;

    /// <summary>
    /// The largest session journal file the reader reads, in bytes. A larger file is reported as
    /// <see cref="JournalProblem.TooLarge"/> before any of it is read, and the reader never reads
    /// more than this many bytes even if the file grows while it is read.
    /// </summary>
    public const long MaxJournalBytes = 64L * 1024 * 1024;

    /// <summary>The marker of a file still being created; never read as a journal file.</summary>
    public const string TemporaryMarker = ".tmp-";

    /// <summary>The journal file name of a session.</summary>
    public static string JournalFileName(SessionId id) => FileStem(id) + JournalExtension;

    /// <summary>The process record file name of a session.</summary>
    public static string ProcessRecordFileName(SessionId id) => FileStem(id) + ProcessRecordSuffix;

    /// <summary>
    /// The session id a file name belongs to, for a name that ends in <paramref name="suffix"/>
    /// and whose stem is a canonical, valid session id. The id is parsed with
    /// <see cref="Guid.TryParseExact(string?, string?, out Guid)"/>, never through a JSON shape of
    /// <see cref="SessionId"/> (WB-019 review advisory A4).
    /// </summary>
    public static bool TryParseFileName(string fileName, string suffix, out SessionId id)
    {
        id = default;
        if (!fileName.EndsWith(suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var stem = fileName[..^suffix.Length];
        if (!Guid.TryParseExact(stem, "D", out var guid) || guid == Guid.Empty)
        {
            return false;
        }

        var candidate = new SessionId(guid);
        if (!string.Equals(FileStem(candidate), stem, StringComparison.Ordinal))
        {
            return false;
        }

        id = candidate;
        return true;
    }

    private static string FileStem(SessionId id)
    {
        if (!id.IsValid)
        {
            throw new ArgumentException("A journal needs a valid session id, not default(SessionId).", nameof(id));
        }

        return id.Value.ToString("D");
    }
}

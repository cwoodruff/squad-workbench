using System.Buffers;
using System.Collections.Frozen;
using System.Text.Json;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;

namespace Workbench.Core.Journal;

/// <summary>
/// The <see cref="IProcessRecordStore"/> over <c>&lt;Journal&gt;/&lt;sessionId&gt;.processes.json</c>.
/// Each file is one JSON object that names its format and version:
/// <c>{"format":"squad-workbench.processes","version":1,"sessionId":"…","processes":[{"pid":…,"startTimeUtc":"…","executablePath":…}]}</c>.
/// </summary>
internal sealed class ProcessRecordStore : IProcessRecordStore
{
    /// <summary>A larger file is not a process record and is never parsed.</summary>
    public const int MaxFileBytes = 256 * 1024;

    private static readonly FrozenSet<string> FileProperties = FrozenSet.Create(
        StringComparer.Ordinal, "format", "version", "sessionId", "processes");

    private static readonly FrozenSet<string> ProcessProperties = FrozenSet.Create(
        StringComparer.Ordinal, "pid", "startTimeUtc", "executablePath");

    private readonly IUserDirectories _directories;
    private readonly Lock _gate = new();

    public ProcessRecordStore(IUserDirectories directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        _directories = directories;
    }

    public string Directory => _directories.Journal;

    public string PathOf(SessionId sessionId) => Path.Combine(Directory, JournalFormat.ProcessRecordFileName(sessionId));

    public void Write(SessionId sessionId, IReadOnlyList<ProcessRecord> processes)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var path = PathOf(sessionId);
        var content = Serialize(sessionId, processes);

        lock (_gate)
        {
            JournalFiles.EnsureDirectory(Directory);
            JournalFiles.WriteAtomically(path, content, overwrite: true);
        }
    }

    public void Clear(SessionId sessionId)
    {
        var path = PathOf(sessionId);
        lock (_gate)
        {
            try
            {
                File.Delete(path);
            }
            catch (DirectoryNotFoundException)
            {
                // No journal folder, so no record: nothing to clear.
            }
        }
    }

    public SessionProcessRecord? Read(SessionId sessionId)
    {
        var path = PathOf(sessionId);
        byte[] content;
        try
        {
            content = ReadCapped(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        return Parse(content, path, sessionId);
    }

    public ProcessRecordScan ReadAll()
    {
        if (!System.IO.Directory.Exists(Directory))
        {
            return new([], []);
        }

        var records = new List<SessionProcessRecord>();
        var unreadable = new List<UnreadableProcessRecord>();
        foreach (var path in System.IO.Directory.EnumerateFiles(Directory, "*" + JournalFormat.ProcessRecordSuffix))
        {
            if (!JournalFormat.TryParseFileName(Path.GetFileName(path), JournalFormat.ProcessRecordSuffix, out var sessionId))
            {
                continue;
            }

            try
            {
                if (Read(sessionId) is { } record)
                {
                    records.Add(record);
                }
            }
            catch (JournalFormatException exception)
            {
                unreadable.Add(new(path, exception.Problem, exception.Message));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(new(path, JournalProblem.Corrupt, $"{path}: the file could not be read ({exception.GetType().Name})."));
            }
        }

        return new(records, unreadable);
    }

    private static byte[] Serialize(SessionId sessionId, IReadOnlyList<ProcessRecord> processes)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("format", JournalFormat.ProcessRecordName);
            writer.WriteNumber("version", JournalFormat.ProcessRecordVersion);
            writer.WriteString("sessionId", sessionId.Value.ToString("D"));
            writer.WriteStartArray("processes");
            foreach (var process in processes)
            {
                ArgumentNullException.ThrowIfNull(process, nameof(processes));
                writer.WriteStartObject();
                writer.WriteNumber("pid", process.Pid);
                JournalJson.WriteTime(writer, "startTimeUtc", process.StartTimeUtc.ToUniversalTime());
                JournalJson.WriteOptional(writer, "executablePath", process.ExecutablePath);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        buffer.Write("\n"u8);
        if (buffer.WrittenCount > MaxFileBytes)
        {
            // Never write a record that Read would refuse.
            throw new JournalRecordTooLargeException(buffer.WrittenCount, MaxFileBytes);
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static SessionProcessRecord Parse(byte[] content, string path, SessionId sessionId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(content, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow });
        }
        catch (JsonException)
        {
            throw JournalJson.Corrupt(path, 1, "The file is not valid JSON.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String
                || format.GetString() != JournalFormat.ProcessRecordName)
            {
                throw new JournalFormatException(path, 1, JournalProblem.NotAJournal, $"The file is not a {JournalFormat.ProcessRecordName} record.");
            }

            if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
            {
                throw new JournalFormatException(path, 1, JournalProblem.NotAJournal, "The record has no format version.");
            }

            if (number != JournalFormat.ProcessRecordVersion)
            {
                throw new JournalFormatException(
                    path,
                    1,
                    JournalProblem.UnsupportedVersion,
                    $"The process record is format version {number}; this build reads version {JournalFormat.ProcessRecordVersion}.");
            }

            var json = JournalJson.Of(root, path, 1, FileProperties);
            if (!Guid.TryParseExact(json.RequiredString("sessionId"), "D", out var guid) || new SessionId(guid) != sessionId)
            {
                throw JournalJson.Corrupt(path, 1, "The record's session id does not match the file name.");
            }

            var processes = new List<ProcessRecord>();
            foreach (var element in json.RequiredArray("processes").EnumerateArray())
            {
                var process = JournalJson.Of(element, path, 1, ProcessProperties);
                var pid = process.RequiredInt32("pid");
                if (pid <= 0)
                {
                    throw JournalJson.Corrupt(path, 1, "A process id is not positive.");
                }

                processes.Add(new ProcessRecord(pid, process.RequiredTime("startTimeUtc"), process.OptionalString("executablePath")));
            }

            return new SessionProcessRecord(sessionId, processes);
        }
    }

    private static byte[] ReadCapped(string path)
    {
        // A link, FIFO, device or a file over the limit is refused before anything is read.
        using var stream = JournalFiles.OpenRegularForRead(path, MaxFileBytes);
        var buffer = new byte[stream.Length];
        stream.ReadExactly(buffer);
        return buffer;
    }
}

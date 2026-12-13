using System.Buffers;
using System.Collections.Frozen;
using System.Text.Json;
using Workbench.Core.Sessions;

namespace Workbench.Core.Journal;

/// <summary>
/// The first line of a session journal: the format and version, then what the session is
/// (spec 2.9 fields known at start). The prompt is not here: it is the session's first User
/// transcript entry (M1 design review G6).
/// </summary>
/// <param name="SessionId">The session. It matches the file name.</param>
/// <param name="CreatedAt">When the session was created.</param>
/// <param name="WorkingDirectory">The folder the session runs in.</param>
/// <param name="RepositoryRoot">The repository the folder belongs to, or null.</param>
/// <param name="ProjectKind">Squad or plain.</param>
/// <param name="RequestedAgent">The agent the user asked for, or null for the default.</param>
/// <param name="Model">The model the user asked for, or null for the default.</param>
internal sealed record JournalHeader(
    SessionId SessionId,
    DateTimeOffset CreatedAt,
    string WorkingDirectory,
    string? RepositoryRoot,
    ProjectKind ProjectKind,
    string? RequestedAgent,
    string? Model)
{
    /// <summary>The header for <paramref name="session"/> as it is when it starts.</summary>
    public static JournalHeader For(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new(
            session.Id,
            session.CreatedAt,
            session.WorkingDirectory,
            session.RepositoryRoot,
            session.ProjectKind,
            session.RequestedAgent,
            session.Model);
    }
}

/// <summary>The last line of a cleanly closed session journal.</summary>
/// <param name="At">When the session ended.</param>
/// <param name="Status">The terminal state.</param>
/// <param name="ExitReason">Why it ended. It belongs to <paramref name="Status"/>.</param>
internal sealed record JournalEnd(DateTimeOffset At, SessionStatus Status, ExitReason ExitReason);

/// <summary>
/// Encodes and decodes the four record kinds of a session journal line. Each line is one JSON
/// object whose first property, <c>type</c>, is <c>header</c>, <c>entry</c>, <c>state</c> or
/// <c>end</c>. Lines are written with <see cref="Utf8JsonWriter"/> rather than a serializer, so
/// the wire format is spelled out here and no type's JSON shape leaks into it (WB-019 review
/// advisory A4: <see cref="SessionId"/> is written as its "D" string, never as an object).
/// </summary>
internal static class JournalRecord
{
    public const string HeaderType = "header";
    public const string EntryType = "entry";
    public const string StateType = "state";
    public const string EndType = "end";

    private const string Type = "type";

    private static readonly FrozenSet<string> HeaderProperties = FrozenSet.Create(
        StringComparer.Ordinal,
        Type, "format", "version", "sessionId", "createdAt", "workingDirectory", "repositoryRoot", "projectKind", "requestedAgent", "model");

    private static readonly FrozenSet<string> EntryProperties = FrozenSet.Create(
        StringComparer.Ordinal,
        Type, "sequence", "time", "kind", "text", "memberName", "toolCallId");

    private static readonly FrozenSet<string> StateProperties = FrozenSet.Create(
        StringComparer.Ordinal,
        Type, "from", "to", "at", "reason", "exitReason");

    private static readonly FrozenSet<string> EndProperties = FrozenSet.Create(
        StringComparer.Ordinal,
        Type, "at", "status", "exitReason");

    private static readonly JsonWriterOptions WriterOptions = new() { Indented = false, SkipValidation = false };

    public static byte[] Header(JournalHeader header) => Line(writer =>
    {
        writer.WriteString(Type, HeaderType);
        writer.WriteString("format", JournalFormat.Name);
        writer.WriteNumber("version", JournalFormat.Version);
        writer.WriteString("sessionId", header.SessionId.Value.ToString("D"));
        JournalJson.WriteTime(writer, "createdAt", header.CreatedAt);
        writer.WriteString("workingDirectory", header.WorkingDirectory);
        JournalJson.WriteOptional(writer, "repositoryRoot", header.RepositoryRoot);
        writer.WriteString("projectKind", header.ProjectKind.ToString());
        JournalJson.WriteOptional(writer, "requestedAgent", header.RequestedAgent);
        JournalJson.WriteOptional(writer, "model", header.Model);
    });

    public static byte[] Entry(TranscriptEntry entry) => Line(writer =>
    {
        writer.WriteString(Type, EntryType);
        writer.WriteNumber("sequence", entry.Sequence);
        JournalJson.WriteTime(writer, "time", entry.Time);
        writer.WriteString("kind", entry.Kind.ToString());
        writer.WriteString("text", entry.Text);
        JournalJson.WriteOptional(writer, "memberName", entry.MemberName);
        JournalJson.WriteOptional(writer, "toolCallId", entry.ToolCallId);
    });

    public static byte[] State(SessionStatusChanged change) => Line(writer =>
    {
        writer.WriteString(Type, StateType);
        writer.WriteString("from", change.From.ToString());
        writer.WriteString("to", change.To.ToString());
        JournalJson.WriteTime(writer, "at", change.At);
        JournalJson.WriteOptional(writer, "reason", change.Reason);
        JournalJson.WriteOptional(writer, "exitReason", change.ExitReason);
    });

    public static byte[] End(JournalEnd end) => Line(writer =>
    {
        writer.WriteString(Type, EndType);
        JournalJson.WriteTime(writer, "at", end.At);
        writer.WriteString("status", end.Status.ToString());
        writer.WriteString("exitReason", end.ExitReason.ToString());
    });

    /// <summary>
    /// Reads the header line. The format name and version are checked before anything else, so a
    /// file of another format or of another version (which may have other fields) is refused as
    /// such, not reported as corrupt.
    /// </summary>
    public static JournalHeader ReadHeader(ReadOnlySpan<byte> line, string path, SessionId expected)
    {
        using var document = Parse(line, path, 1);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty(Type, out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != HeaderType
            || !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || format.GetString() != JournalFormat.Name)
        {
            throw new JournalFormatException(path, 1, JournalProblem.NotAJournal, $"The first line is not a {JournalFormat.Name} header.");
        }

        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
        {
            throw new JournalFormatException(path, 1, JournalProblem.NotAJournal, "The header has no format version.");
        }

        if (number != JournalFormat.Version)
        {
            throw new JournalFormatException(
                path,
                1,
                JournalProblem.UnsupportedVersion,
                $"The journal is format version {number}; this build reads version {JournalFormat.Version}.");
        }

        var json = JournalJson.Of(root, path, 1, HeaderProperties);
        var sessionIdText = json.RequiredString("sessionId");
        if (!Guid.TryParseExact(sessionIdText, "D", out var guid) || new SessionId(guid) != expected)
        {
            throw JournalJson.Corrupt(path, 1, "The header's session id does not match the file name.");
        }

        var workingDirectory = json.RequiredString("workingDirectory");
        return new JournalHeader(
            expected,
            json.RequiredTime("createdAt"),
            workingDirectory,
            json.OptionalString("repositoryRoot"),
            json.RequiredEnum<ProjectKind>("projectKind"),
            json.OptionalString("requestedAgent"),
            json.OptionalString("model"));
    }

    /// <summary>Reads a line after the header: one of an entry, a state change or the end record.</summary>
    public static object ReadBody(ReadOnlySpan<byte> line, string path, long lineNumber, SessionId sessionId)
    {
        using var document = Parse(line, path, lineNumber);
        var root = document.RootElement;
        var type = root.ValueKind == JsonValueKind.Object && root.TryGetProperty(Type, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

        return type switch
        {
            EntryType => ReadEntry(JournalJson.Of(root, path, lineNumber, EntryProperties), path, lineNumber),
            StateType => ReadState(JournalJson.Of(root, path, lineNumber, StateProperties), path, lineNumber, sessionId),
            EndType => ReadEnd(JournalJson.Of(root, path, lineNumber, EndProperties), path, lineNumber),
            _ => throw JournalJson.Corrupt(path, lineNumber, "The record has no known type."),
        };
    }

    private static TranscriptEntry ReadEntry(JournalJson json, string path, long lineNumber)
    {
        var sequence = json.RequiredInt64("sequence");
        if (sequence < 0)
        {
            throw JournalJson.Corrupt(path, lineNumber, "The entry's sequence number is negative.");
        }

        return new TranscriptEntry(
            sequence,
            json.RequiredTime("time"),
            json.RequiredEnum<TranscriptEntryKind>("kind"),
            json.OptionalString("text") ?? throw JournalJson.Corrupt(path, lineNumber, "The entry has no text."),
            json.OptionalString("memberName"),
            json.OptionalString("toolCallId"));
    }

    private static SessionStatusChanged ReadState(JournalJson json, string path, long lineNumber, SessionId sessionId)
    {
        var from = json.RequiredEnum<SessionStatus>("from");
        var to = json.RequiredEnum<SessionStatus>("to");
        var exitReason = json.OptionalEnum<ExitReason>("exitReason");
        try
        {
            SessionStateMachine.Move(from, to, exitReason);
        }
        catch (InvalidSessionTransitionException)
        {
            throw JournalJson.Corrupt(path, lineNumber, "The state change is not a transition of spec 2.9.");
        }

        return new SessionStatusChanged(sessionId, from, to, json.RequiredTime("at"), json.OptionalString("reason"), exitReason);
    }

    private static JournalEnd ReadEnd(JournalJson json, string path, long lineNumber)
    {
        var status = json.RequiredEnum<SessionStatus>("status");
        var exitReason = json.RequiredEnum<ExitReason>("exitReason");
        if (SessionStateMachine.TerminalStateOf(exitReason) != status)
        {
            throw JournalJson.Corrupt(path, lineNumber, "The end record's exit reason does not belong to its state.");
        }

        return new JournalEnd(json.RequiredTime("at"), status, exitReason);
    }

    private static JsonDocument Parse(ReadOnlySpan<byte> line, string path, long lineNumber)
    {
        var reader = new Utf8JsonReader(line, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false });
        JsonDocument document;
        try
        {
            document = JsonDocument.ParseValue(ref reader);
        }
        catch (JsonException)
        {
            // The parser's message quotes the offending character; the record's content stays out of it.
            throw JournalJson.Corrupt(path, lineNumber, "The line is not valid JSON.");
        }

        // ParseValue reads one value and stops. The writer ends every line right after its value,
        // so anything left (garbage, a second record, the CR of a CRLF line, even a space) means
        // the line was not written by it.
        if (reader.BytesConsumed != line.Length)
        {
            document.Dispose();
            throw JournalJson.Corrupt(path, lineNumber, "The line has content after its record.");
        }

        return document;
    }

    /// <summary>One record as UTF-8 JSON followed by a line feed, ready for a single write.</summary>
    /// <exception cref="JournalRecordTooLargeException">The record is larger than <see cref="JournalFormat.MaxRecordBytes"/>.</exception>
    private static byte[] Line(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        if (buffer.WrittenCount > JournalFormat.MaxRecordBytes)
        {
            throw new JournalRecordTooLargeException(buffer.WrittenCount, JournalFormat.MaxRecordBytes);
        }

        buffer.Write("\n"u8);
        return buffer.WrittenSpan.ToArray();
    }
}

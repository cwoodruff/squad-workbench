using System.Globalization;
using System.Text;
using Workbench.Core.Runtime;

namespace Workbench.Core.SquadContext;

/// <summary>
/// The <see cref="ISquadRosterReader"/> (WB-052): reads Squad's Team Capabilities block, and falls
/// back to <c>team.md</c> when the block is missing, pending, malformed, or its file is refused or
/// unreadable. Both files are read through <see cref="ConfinedFile"/> (SEC-07).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>Both line ending styles are accepted (CRLF and lone CR become LF), and a UTF-8
/// byte order mark is skipped. Invalid UTF-8 becomes U+FFFD.</description></item>
/// <item><description>The block is the text between Squad 2.0's BEGIN and END markers. It is
/// complete only when its <c>squad:capabilities</c> comment says <c>schema=1</c> with no
/// <c>status</c>, and its specialist and routing-hint tables have exactly the row counts the
/// comment states. Anything else is malformed and treated as absent (spec 2.14).</description></item>
/// <item><description><c>team.md</c> tables are read by header name (<c>Name</c>, <c>Role</c>,
/// <c>Charter</c>), not position, from the sections Squad 2.0 writes members into: Members (or
/// Team Roster), Built-in Support Agents and Coding Agent. The Coordinator row is not a member.</description></item>
/// <item><description>A member's id is the <c>agents/&lt;id&gt;/</c> folder in its <c>team.md</c>
/// charter path; with no charter path (and always for the block), it is derived from the name as
/// Squad 2.0's <c>memberId</c> does. An id that fails SEC-11 becomes null with a warning; the
/// member stays listed.</description></item>
/// </list>
/// </remarks>
internal sealed class SquadRosterReader : ISquadRosterReader
{
    /// <summary>The capabilities file under the project directory.</summary>
    public static readonly IReadOnlyList<string> AgentFileSegments = [".github", "agents", "squad.agent.md"];

    /// <summary>The roster file name in the squad directory.</summary>
    public const string TeamFileName = "team.md";

    /// <summary>The largest agent file parsed. Squad 2.0's file is about 82 KB.</summary>
    public const int MaxAgentFileBytes = 512 * 1024;

    /// <summary>The largest <c>team.md</c> parsed. Squad 2.0's file is about 1 KB.</summary>
    public const int MaxTeamFileBytes = 256 * 1024;

    /// <summary>
    /// The most members read from either file. Squad 2.0 writes at most 24 into the block; a
    /// roster with more is treated as unreadable rather than cut short (T-A8, SEC-09).
    /// </summary>
    public const int MaxMembers = 256;

    /// <summary>The most routing-hint rows read from the block; more makes the block malformed.</summary>
    public const int MaxHints = 256;

    /// <summary>The most routing hints one member may have; more makes the block malformed.</summary>
    public const int MaxHintsPerMember = 64;

    /// <summary>Squad 2.0's opening marker of the generated region.</summary>
    public const string BeginMarker = "<!-- SQUAD:TEAM-CAPABILITIES:BEGIN -->";

    /// <summary>Squad 2.0's closing marker of the generated region.</summary>
    public const string EndMarker = "<!-- SQUAD:TEAM-CAPABILITIES:END -->";

    private const string HeaderPrefix = "<!-- squad:capabilities";

    private const string AgentFileLabel = "capabilities file (.github/agents/squad.agent.md)";

    private const string TeamFileLabel = "team.md";

    /// <summary>Squad 2.0's fixed ids for its four built-in support agents (cast.js <c>BUILTIN_IDS</c>).</summary>
    private static readonly Dictionary<string, string> BuiltinIds = new(StringComparer.Ordinal)
    {
        ["scribe"] = "scribe",
        ["ralph"] = "ralph",
        ["rai"] = "rai",
        ["factchecker"] = "fact-checker",
    };

    /// <summary>The <c>team.md</c> sections Squad 2.0 writes member rows into.</summary>
    private static readonly string[] TeamSections = ["members", "team roster", "built-in support agents", "coding agent"];

    /// <summary>How the Team Capabilities block was found.</summary>
    internal enum BlockState
    {
        /// <summary>No BEGIN marker: the file has no block.</summary>
        Missing,

        /// <summary>The block is Squad's <c>status=pending</c> placeholder.</summary>
        Pending,

        /// <summary>The block is there but does not have Squad 2.0's shape.</summary>
        Malformed,

        /// <summary>The block was read.</summary>
        Complete,
    }

    /// <summary>What <c>team.md</c> gave.</summary>
    internal enum TeamState
    {
        /// <summary>No member section has a table with Name and Role columns.</summary>
        NoRoster,

        /// <summary>The roster was read.</summary>
        Roster,

        /// <summary>The member tables hold more than <see cref="MaxMembers"/> members.</summary>
        TooManyMembers,
    }

    /// <inheritdoc />
    public async Task<SquadRoster> ReadAsync(SquadRoot root, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(root);
        var warnings = new List<SquadWarning>();

        var agentFile = await ReadAsync(root, SquadPaths.TryUnderProjectDirectory(root, AgentFileSegments, out var agentSegments), agentSegments, MaxAgentFileBytes, AgentFileLabel, warnings, ct).ConfigureAwait(false);
        if (agentFile is not null)
        {
            var (state, members, blockWarnings) = ParseCapabilities(agentFile);
            if (state == BlockState.Complete)
            {
                warnings.AddRange(blockWarnings);
                return new SquadRoster(RosterSource.CapabilitiesBlock, members, warnings.AsReadOnly());
            }

            if (state == BlockState.Malformed)
            {
                warnings.Add(new(SquadWarningKind.Unreadable, $"The Team Capabilities block in the {AgentFileLabel} is malformed, so it was ignored."));
            }
        }

        var teamFile = await ReadAsync(root, SquadPaths.TryUnderSquadDirectory(root, [TeamFileName], out var teamSegments), teamSegments, MaxTeamFileBytes, TeamFileLabel, warnings, ct).ConfigureAwait(false);
        if (teamFile is not null)
        {
            var (state, members, teamWarnings) = ParseTeamMd(teamFile);
            switch (state)
            {
                case TeamState.Roster:
                    warnings.AddRange(teamWarnings);
                    return new SquadRoster(RosterSource.TeamMd, members, warnings.AsReadOnly());
                case TeamState.TooManyMembers:
                    warnings.Add(new(SquadWarningKind.Unreadable, $"The Squad {TeamFileLabel} lists more than {MaxMembers.ToString(CultureInfo.InvariantCulture)} members, so it was ignored."));
                    break;
                default:
                    warnings.Add(new(SquadWarningKind.Unreadable, $"The Squad {TeamFileLabel} has no roster table with Name and Role columns, so it was ignored."));
                    break;
            }
        }

        return new SquadRoster(RosterSource.None, [], warnings.AsReadOnly());
    }

    /// <summary>Finds and parses the Team Capabilities block in the agent file's text. Never throws.</summary>
    internal static (BlockState State, IReadOnlyList<SquadMember> Members, IReadOnlyList<SquadWarning> Warnings) ParseCapabilities(string text)
    {
        text = Normalize(text);
        var begin = text.IndexOf(BeginMarker, StringComparison.Ordinal);
        if (begin < 0)
        {
            return (BlockState.Missing, [], []);
        }

        var end = text.IndexOf(EndMarker, begin, StringComparison.Ordinal);
        if (end < 0 || text.IndexOf(BeginMarker, begin + BeginMarker.Length, StringComparison.Ordinal) >= 0)
        {
            return (BlockState.Malformed, [], []);
        }

        var lines = text[(begin + BeginMarker.Length)..end].Split('\n');
        var headerIndex = Array.FindIndex(lines, line => line.Trim().StartsWith(HeaderPrefix, StringComparison.Ordinal));
        if (headerIndex < 0 || !TryAttributes(lines[headerIndex].Trim(), out var attributes))
        {
            return (BlockState.Malformed, [], []);
        }

        if (!attributes.TryGetValue("schema", out var schema) || schema != "1")
        {
            return (BlockState.Malformed, [], []);
        }

        if (attributes.TryGetValue("status", out var status))
        {
            return (status == "pending" ? BlockState.Pending : BlockState.Malformed, [], []);
        }

        if (!TryCount(attributes, "specialists", out var specialistCount)
            || !TryCount(attributes, "hints", out var hintCount)
            || specialistCount > MaxMembers
            || hintCount > MaxHints)
        {
            return (BlockState.Malformed, [], []);
        }

        var body = lines[(headerIndex + 1)..];
        if (Section(body, "Available specialists") is not { } specialistLines
            || !TryTable(specialistLines, escaped: true, out var specialists)
            || Section(body, "Routing hints") is not { } hintLines
            || !TryTable(hintLines, escaped: true, out var hints))
        {
            return (BlockState.Malformed, [], []);
        }

        var agentColumn = Column(specialists.Headers, "agent");
        var roleColumn = Column(specialists.Headers, "role");
        var authorityColumn = Column(specialists.Headers, "authority");
        var domainColumn = Column(hints.Headers, "domain");
        var routeColumn = Column(hints.Headers, "route to");
        if (specialists.Rows.Count != specialistCount
            || hints.Rows.Count != hintCount
            || (specialists.Rows.Count > 0 && (agentColumn < 0 || roleColumn < 0))
            || (hints.Rows.Count > 0 && (domainColumn < 0 || routeColumn < 0))
            || specialists.Rows.Any(row => row.Length != specialists.Headers.Length || row[agentColumn].Length == 0)
            || hints.Rows.Any(row => row.Length != hints.Headers.Length))
        {
            return (BlockState.Malformed, [], []);
        }

        // One pass over the hints, so the work and the output grow with the input, not with
        // specialists times hints (T-A8).
        var routes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var hint in hints.Rows)
        {
            var domain = hint[domainColumn];
            if (domain.Length == 0)
            {
                continue;
            }

            foreach (var target in hint[routeColumn].Split(", ").Distinct(StringComparer.Ordinal))
            {
                if (!routes.TryGetValue(target, out var domains))
                {
                    routes[target] = domains = [];
                }

                if (domains.Count == MaxHintsPerMember)
                {
                    return (BlockState.Malformed, [], []);
                }

                domains.Add(domain);
            }
        }

        var warnings = new List<SquadWarning>();
        var members = new List<SquadMember>();
        foreach (var row in specialists.Rows)
        {
            var name = row[agentColumn];
            string[] routing = routes.TryGetValue(name, out var found) ? [.. found] : [];
            var id = ValidId(MemberId(name), members.Count + 1, AgentFileLabel, warnings);
            members.Add(new SquadMember(
                name,
                Optional(row[roleColumn]),
                authorityColumn >= 0 ? Optional(row[authorityColumn]) : null,
                routing,
                id));
        }

        return (BlockState.Complete, members.AsReadOnly(), warnings.AsReadOnly());
    }

    /// <summary>
    /// Parses the member tables of <c>team.md</c>: the first table of each member section. A section
    /// runs to the next level-2 heading, by the same rule that starts one, so sections never
    /// overlap. Never throws.
    /// </summary>
    internal static (TeamState State, IReadOnlyList<SquadMember> Members, IReadOnlyList<SquadWarning> Warnings) ParseTeamMd(string text)
    {
        var lines = Normalize(text).Split('\n');
        var warnings = new List<SquadWarning>();
        var members = new List<SquadMember>();
        var hasRoster = false;
        for (var i = 0; i < lines.Length; i++)
        {
            if (!IsTeamSection(lines[i]))
            {
                continue;
            }

            var sectionEnd = Array.FindIndex(lines, i + 1, IsLevel2Heading);
            var section = lines[(i + 1)..(sectionEnd < 0 ? lines.Length : sectionEnd)];
            if (!TryTable(section, escaped: false, out var table))
            {
                continue;
            }

            var nameColumn = Column(table.Headers, "name");
            var roleColumn = Column(table.Headers, "role");
            var charterColumn = Column(table.Headers, "charter");
            if (nameColumn < 0 || roleColumn < 0)
            {
                continue;
            }

            hasRoster = true;
            foreach (var row in table.Rows)
            {
                var name = Cell(row, nameColumn);
                if (name.Length == 0)
                {
                    continue;
                }

                if (members.Count == MaxMembers)
                {
                    return (TeamState.TooManyMembers, [], []);
                }

                var id = ValidId(IdFromCharter(Cell(row, charterColumn), name), members.Count + 1, TeamFileLabel, warnings);
                members.Add(new SquadMember(name, Optional(Cell(row, roleColumn)), null, [], id));
            }
        }

        return (hasRoster ? TeamState.Roster : TeamState.NoRoster, members.AsReadOnly(), warnings.AsReadOnly());
    }

    /// <summary>
    /// Squad 2.0's <c>memberId</c>: a built-in's fixed id, otherwise the name in lower case. Only
    /// ASCII letters are lowered, so a non-ASCII name keeps a character that fails SEC-11.
    /// </summary>
    internal static string MemberId(string name)
    {
        var key = new string([.. name.Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant)]);
        if (name.All(char.IsAscii) && BuiltinIds.TryGetValue(key, out var builtin))
        {
            return builtin;
        }

        return string.Create(name.Length, name, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = char.IsAsciiLetterUpper(source[i]) ? (char)(source[i] + ('a' - 'A')) : source[i];
            }
        });
    }

    /// <summary>
    /// The id in a <c>team.md</c> charter cell. Squad writes <c>.squad/agents/&lt;id&gt;/charter.md</c>
    /// (in backticks), or a dash when there is no charter; then the id comes from the name. Any
    /// other text gives no usable id, so a charter path cannot point elsewhere.
    /// </summary>
    private static string? IdFromCharter(string charter, string name)
    {
        const string prefix = ".squad/agents/";
        const string suffix = "/charter.md";
        var path = charter.Replace("`", string.Empty, StringComparison.Ordinal).Trim();
        if (path.Length == 0 || path is "—" or "–" or "-")
        {
            return MemberId(name);
        }

        return path.Length > prefix.Length + suffix.Length
            && path.StartsWith(prefix, StringComparison.Ordinal)
            && path.EndsWith(suffix, StringComparison.Ordinal)
            ? path[prefix.Length..^suffix.Length]
            : null;
    }

    /// <summary>Returns the id when it passes SEC-11; otherwise null, with a warning that does not repeat it.</summary>
    private static string? ValidId(string? id, int position, string file, List<SquadWarning> warnings)
    {
        if (RuntimeNames.IsValid(id))
        {
            return id;
        }

        warnings.Add(new(
            SquadWarningKind.InvalidName,
            $"Roster member {position.ToString(CultureInfo.InvariantCulture)} in the {file} has an agent id that is not a valid name ({RuntimeNames.Pattern}). The member is listed, but its charter and history are not available."));
        return null;
    }

    private static async Task<string?> ReadAsync(
        SquadRoot root,
        bool underRoot,
        string[] segments,
        int capBytes,
        string label,
        List<SquadWarning> warnings,
        CancellationToken ct)
    {
        if (!underRoot)
        {
            warnings.Add(RefusedWarning(label));
            return null;
        }

        ConfinedRead read;
        try
        {
            read = await ConfinedFile.ReadAsync(root.AcceptedRoot, segments, capBytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            warnings.Add(new(SquadWarningKind.Unreadable, $"The Squad {label} could not be read, so it was ignored."));
            return null;
        }

        switch (read)
        {
            case ConfinedRead.Absent:
                return null;
            case ConfinedRead.Refused:
                warnings.Add(RefusedWarning(label));
                return null;
            case ConfinedRead.Found { Truncated: true }:
                warnings.Add(new(SquadWarningKind.Unreadable, $"The Squad {label} is larger than {capBytes.ToString(CultureInfo.InvariantCulture)} bytes, so it was ignored."));
                return null;
            case ConfinedRead.Found found:
                ReadOnlySpan<byte> bom = [0xEF, 0xBB, 0xBF];
                var bytes = found.Bytes.AsSpan();
                return Encoding.UTF8.GetString(bytes.StartsWith(bom) ? bytes[bom.Length..] : bytes);
            default:
                throw new InvalidOperationException("Unexpected read outcome.");
        }
    }

    private static SquadWarning RefusedWarning(string label) =>
        new(SquadWarningKind.Refused, $"The Squad {label} was not read: it, or a folder on its path, is a link that leaves the project, or it is not a regular file (SEC-07).");

    private static string Normalize(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>A level-2 heading: <c>##</c> but not <c>###</c>, with or without a space after it.</summary>
    private static bool IsLevel2Heading(string line)
    {
        var trimmed = line.Trim();
        return trimmed.StartsWith("##", StringComparison.Ordinal) && !trimmed.StartsWith("###", StringComparison.Ordinal);
    }

    private static bool IsTeamSection(string line)
    {
        if (!IsLevel2Heading(line))
        {
            return false;
        }

        var heading = line.Trim()[2..].Trim();
        return TeamSections.Any(section => heading.Equals(section, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The lines under the <c>### heading</c> of the block, up to the next <c>###</c>; null when there is no such heading.</summary>
    private static string[]? Section(string[] lines, string heading)
    {
        var start = Array.FindIndex(lines, line => line.Trim().Equals("### " + heading, StringComparison.OrdinalIgnoreCase));
        if (start < 0)
        {
            return null;
        }

        var end = Array.FindIndex(lines, start + 1, line => line.TrimStart().StartsWith('#'));
        return lines[(start + 1)..(end < 0 ? lines.Length : end)];
    }

    /// <summary>
    /// The first table in <paramref name="lines"/>: the first run of consecutive <c>|</c> lines,
    /// read as a header row, a delimiter row, then rows. Any later table is ignored, so its rows are
    /// never read against this header. No table at all is an empty table. False when the table has
    /// no delimiter row under its header.
    /// </summary>
    private static bool TryTable(string[] lines, bool escaped, out Table table)
    {
        var rows = lines
            .Select(line => line.Trim())
            .SkipWhile(line => !line.StartsWith('|'))
            .TakeWhile(line => line.StartsWith('|'))
            .Select(line => SplitRow(line, escaped))
            .ToList();
        if (rows.Count == 0)
        {
            table = new Table([], []);
            return true;
        }

        if (rows.Count < 2 || !rows[1].All(IsDelimiterCell))
        {
            table = new Table([], []);
            return false;
        }

        table = new Table(rows[0], rows.Skip(2).Where(row => !row.All(IsDelimiterCell)).ToList());
        return true;
    }

    private static bool IsDelimiterCell(string cell)
    {
        var core = cell.Trim(':');
        return core.Length > 0 && core.All(c => c == '-');
    }

    /// <summary>
    /// Splits a table row on its pipes. In the block, Squad escapes <c>\</c> and <c>|</c> with a
    /// backslash, so <paramref name="escaped"/> undoes that; <c>team.md</c> has no escapes.
    /// </summary>
    private static string[] SplitRow(string line, bool escaped)
    {
        var inner = line[1..];
        var cells = new List<string>();
        var cell = new StringBuilder();
        for (var i = 0; i < inner.Length; i++)
        {
            var c = inner[i];
            if (escaped && c == '\\' && i + 1 < inner.Length)
            {
                cell.Append(inner[++i]);
            }
            else if (c == '|')
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(c);
            }
        }

        var last = cell.ToString().Trim();
        if (last.Length > 0)
        {
            cells.Add(last);
        }

        return [.. cells];
    }

    private static int Column(string[] headers, string name) =>
        Array.FindIndex(headers, header => header.Replace("*", string.Empty, StringComparison.Ordinal).Trim().Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string Cell(string[] row, int column) => column >= 0 && column < row.Length ? row[column] : string.Empty;

    private static string? Optional(string cell) => cell.Length == 0 || cell is "—" or "–" or "-" ? null : cell;

    private static bool TryAttributes(string header, out Dictionary<string, string> attributes)
    {
        attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!header.EndsWith("-->", StringComparison.Ordinal) || header.Length < HeaderPrefix.Length + 4 || header[HeaderPrefix.Length] != ' ')
        {
            return false;
        }

        var tokens = header[HeaderPrefix.Length..^3].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var equals = token.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0 || !attributes.TryAdd(token[..equals], token[(equals + 1)..]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryCount(Dictionary<string, string> attributes, string key, out int count)
    {
        count = 0;
        return attributes.TryGetValue(key, out var value)
            && value.Length is > 0 and <= 6
            && value.All(char.IsAsciiDigit)
            && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out count);
    }

    private sealed record Table(string[] Headers, List<string[]> Rows);
}

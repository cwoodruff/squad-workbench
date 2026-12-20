using System.Globalization;
using System.Text;
using System.Text.Json;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// The Squad fixture set under <c>tests/fixtures/squad/</c> (WB-014) and the Squad versions this
/// suite covers (WB-060). <c>fixtures.json</c> is the list of fixtures; README.md and
/// REFRESHING.md describe them and how to refresh them.
/// </summary>
internal static class SquadFixtureSet
{
    /// <summary>
    /// The oldest Squad CLI version the fixtures were captured from. Keep in step with the
    /// "Squad versions covered" section of REFRESHING.md.
    /// </summary>
    public static readonly Version MinimumSquadVersion = new(2, 0, 0);

    /// <summary>
    /// The newest Squad CLI version the fixtures were captured from, or checked against with
    /// REFRESHING.md. Raise it only after a refresh against that version.
    /// </summary>
    public static readonly Version MaximumSquadVersion = new(2, 0, 0);

    /// <summary>Files in the fixture folder that describe the fixtures rather than being one.</summary>
    public static readonly IReadOnlyList<string> DescriptionFiles = ["README.md", "REFRESHING.md", "fixtures.json"];

    public static string Folder { get; } = RepositoryLayout.PathOf("tests", "fixtures", "squad");

    /// <summary>The fixtures listed in <c>fixtures.json</c>, in file order.</summary>
    public static IReadOnlyList<Entry> Manifest { get; } = LoadManifest();

    /// <summary>The manifest's own top-level <c>squadVersion</c>.</summary>
    public static string ManifestSquadVersion { get; } = ReadManifestVersion();

    public static string PathOf(string relative) => Path.Combine([Folder, .. relative.Split('/')]);

    public static byte[] Bytes(string relative) => File.ReadAllBytes(PathOf(relative));

    public static string Text(string relative) => File.ReadAllText(PathOf(relative));

    /// <summary>Every file under the fixture folder, as a manifest-style relative path.</summary>
    public static IEnumerable<string> FilesOnDisk() =>
        Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Folder, path).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(path => !DescriptionFiles.Contains(path, StringComparer.Ordinal));

    /// <summary>A three-part version such as <c>2.0.0</c>; null for anything else (a prerelease suffix included).</summary>
    public static Version? ParseVersion(string? text) =>
        text is not null
        && text.Split('.') is [var major, var minor, var patch]
        && new[] { major, minor, patch }.All(part => part.Length is > 0 and <= 6 && part.All(char.IsAsciiDigit))
            ? new Version(int.Parse(major, CultureInfo.InvariantCulture), int.Parse(minor, CultureInfo.InvariantCulture), int.Parse(patch, CultureInfo.InvariantCulture))
            : null;

    public static bool IsCovered(Version version) => version >= MinimumSquadVersion && version <= MaximumSquadVersion;

    // ---- One-line summaries of what each parser makes of some bytes. The suite's tables compare these. ----

    /// <summary><see cref="HealthReportParser"/>: overall, check statuses, backend, team root, CLI version; or the problem.</summary>
    public static string Health(byte[] bytes)
    {
        var report = HealthReportParser.Parse(bytes, out var problem);
        if (report is null)
        {
            return "rejected: " + problem;
        }

        var overall = report.OverallPass switch { true => "pass", false => "fail", null => "unknown" };
        var checks = string.Join(' ', report.Checks.Select(check => check.IsKnownCheck ? check.Status.ToString() : $"{check.Id}={check.Status}"));
        return $"{overall} | {checks} | backend={report.Metadata.StateBackend ?? "-"} | teamRoot={report.Metadata.ResolvedTeamRoot ?? "-"} | cli={report.CliVersion ?? "-"}";
    }

    /// <summary><see cref="SquadConfigReader"/>: the status and every key it sets, then the warning count.</summary>
    public static string Config(byte[] bytes)
    {
        var config = SquadConfigReader.Parse(bytes);
        var parts = new List<string> { config.Status.ToString() };
        Add(parts, "defaultModel", config.DefaultModel);
        if (config.AgentModelOverrides.Count > 0)
        {
            parts.Add("overrides=" + string.Join(',', config.AgentModelOverrides.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}:{pair.Value}")));
        }

        Add(parts, "profile", config.ModelProfile?.ToString());
        Add(parts, "economy", config.EconomyMode?.ToString());
        Add(parts, "maxCategory", config.MaxCategory?.ToString());
        Add(parts, "clients", config.Clients is null ? null : "[" + string.Join(',', config.Clients) + "]");
        Add(parts, "backend", config.StateBackend?.ToString());
        Add(parts, "teamRoot", config.TeamRoot);
        Add(parts, "stateLocation", config.StateLocation);
        Add(parts, "projectKey", config.ProjectKey);
        parts.Add("warnings=" + config.Warnings.Count.ToString(CultureInfo.InvariantCulture));
        return string.Join(" | ", parts);
    }

    /// <summary><see cref="SquadRosterReader.ParseCapabilities"/>: the block state and its members.</summary>
    public static string Capabilities(byte[] bytes)
    {
        var (state, members, warnings) = SquadRosterReader.ParseCapabilities(Decode(bytes));
        return $"{state} | {Members(members, withBlockFields: true)} | warnings={warnings.Count.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary><see cref="SquadRosterReader.ParseTeamMd"/>: the roster state and its members.</summary>
    public static string TeamMd(byte[] bytes)
    {
        var (state, members, warnings) = SquadRosterReader.ParseTeamMd(Decode(bytes));
        return $"{state} | {Members(members, withBlockFields: false)} | warnings={warnings.Count.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>Members as <c>name/role/id</c> (and authority and hints for the block), separated by <c>; </c>.</summary>
    public static string Members(IEnumerable<SquadMember> members, bool withBlockFields) =>
        string.Join("; ", members.Select(member => withBlockFields
            ? $"{member.DisplayName}/{member.Role ?? "-"}/{member.Authority ?? "-"}/[{string.Join(',', member.RoutingHints)}]/{member.Id ?? "-"}"
            : $"{member.DisplayName}/{member.Role ?? "-"}/{member.Id ?? "-"}"));

    private static string Decode(byte[] bytes) => Encoding.UTF8.GetString(bytes);

    private static void Add(List<string> parts, string name, string? value)
    {
        if (value is not null)
        {
            parts.Add($"{name}={value}");
        }
    }

    private static List<Entry> LoadManifest()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(PathOf("fixtures.json")));
        return
        [
            .. manifest.RootElement.GetProperty("fixtures").EnumerateArray().Select(entry => new Entry(
                entry.GetProperty("path").GetString()!,
                entry.GetProperty("squadVersion").GetString()!,
                entry.GetProperty("variant").GetString()!,
                entry.TryGetProperty("exitCode", out var exit) ? exit.GetInt32() : null)),
        ];
    }

    private static string ReadManifestVersion()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(PathOf("fixtures.json")));
        return manifest.RootElement.GetProperty("squadVersion").GetString()!;
    }

    /// <summary>One <c>fixtures.json</c> entry. <paramref name="ExitCode"/> is set for health reports only.</summary>
    public sealed record Entry(string Path, string SquadVersion, string Variant, int? ExitCode);
}

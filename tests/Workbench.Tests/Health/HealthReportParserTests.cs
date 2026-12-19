using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Workbench.Core.Health;

namespace Workbench.Tests.Health;

/// <summary>
/// <see cref="HealthReportParser"/> (WB-050) against every WB-014 health fixture, and against
/// hostile reports: unknown statuses and ids, extra fields, size and depth caps, SEC-11 names and
/// SEC-10 display text.
/// </summary>
public sealed class HealthReportParserTests
{
    /// <summary>Each WB-014 health fixture with its expected result (README "Health reports" table).</summary>
    internal static readonly (string Path, bool? Overall, string Statuses, string Backend, string TeamRoot)[] FixtureRows =
    [
        // path, overall, check statuses in Squad's order, metadata stateBackend, resolvedTeamRoot
        ("health/pass.json", true, "Pass Pass Pass Skip Skip", "local", "/workspace/copilot/project"),
        ("health/info.json", true, "Info Pass Pass Skip Skip", "local", "/workspace/copilot/project"),
        ("health/warn.json", true, "Pass Pass Warn Skip Skip", "local", "/workspace/copilot/project"),
        ("health/fail.json", false, "Fail Fail Fail Skip Skip", "local", "/workspace/copilot/project"),
        ("health/no-squad.json", false, "Fail Fail Fail Skip Skip", "local", "/workspace/plain/project"),
        ("health/state-local.json", false, "Fail Fail Fail Pass Skip", "local", "/workspace/plain/project"),
        ("health/state-orphan.json", false, "Fail Fail Fail Pass Skip", "orphan", "/workspace/orphan/project"),
        ("health/state-two-layer.json", false, "Fail Fail Fail Pass Skip", "two-layer", "/workspace/two-layer/project"),
        ("health/state-external-stub.json", true, "Pass Pass Pass Pass Skip", "local", "/workspace/plain/project"),
        ("health/linked.json", true, "Pass Pass Pass Skip Skip", "local", "/workspace/linked/team"),
        ("linked/health-before-cast.json", false, "Fail Fail Fail Skip Skip", "local", "/workspace/linked/team"),
    ];

    public static TheoryData<string, bool?, string, string, string> Fixtures
    {
        get
        {
            var data = new TheoryData<string, bool?, string, string, string>();
            foreach (var row in FixtureRows)
            {
                data.Add(row.Path, row.Overall, row.Statuses, row.Backend, row.TeamRoot);
            }

            return data;
        }
    }

    internal static string FixturePath(string relative) =>
        RepositoryLayout.PathOf(["tests", "fixtures", "squad", .. relative.Split('/')]);

    /// <summary>AC 1: every health fixture from WB-014 parses to the expected result.</summary>
    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryWb014FixtureParsesToTheExpectedResult(string fixture, bool? overall, string statuses, string backend, string teamRoot)
    {
        var bytes = File.ReadAllBytes(FixturePath(fixture));

        var report = HealthReportParser.Parse(bytes, out var problem);

        Assert.Null(problem);
        Assert.NotNull(report);
        Assert.Equal(overall, report.OverallPass);
        Assert.Equal(HealthCheck.KnownIds, report.Checks.Select(check => check.Id));
        Assert.All(report.Checks, check => Assert.True(check.IsKnownCheck));
        Assert.Equal(statuses, string.Join(' ', report.Checks.Select(check => check.Status)));
        Assert.Equal("2.0.0", report.CliVersion);
        Assert.Equal(new HealthMetadata(backend, teamRoot, teamRoot + "/.squad"), report.Metadata);

        // Messages and diagnostics are the report's own text: ordinary text passes through unchanged.
        using var raw = JsonDocument.Parse(bytes);
        var rawChecks = raw.RootElement.GetProperty("checks").EnumerateArray().ToList();
        for (var i = 0; i < rawChecks.Count; i++)
        {
            Assert.Equal(rawChecks[i].GetProperty("message").GetString(), report.Checks[i].Message);
            var rawDiagnostics = rawChecks[i].TryGetProperty("diagnostics", out var list)
                ? list.EnumerateArray().Select(item => item.GetString()!).ToList()
                : [];
            Assert.Equal(rawDiagnostics, report.Checks[i].Diagnostics);
        }
    }

    /// <summary>The table above covers every health report that fixtures.json lists, so a new fixture cannot be skipped.</summary>
    [Fact]
    public void EveryHealthFixtureInTheManifestIsCovered()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(FixturePath("fixtures.json")));
        var healthFixtures = manifest.RootElement.GetProperty("fixtures").EnumerateArray()
            .Where(entry => entry.TryGetProperty("exitCode", out _))
            .Select(entry => entry.GetProperty("path").GetString()!)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(healthFixtures, FixtureRows.Select(row => row.Path).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// AC 2: a report with a made-up status still renders, with that check shown as unknown. An
    /// unknown check id and unknown fields at every level do not reject the report either.
    /// </summary>
    [Fact]
    public void AMadeUpStatusIsShownAsUnknownAndTheReportStillParses()
    {
        var report = Mutated(root =>
        {
            root["checks"]![2]!["status"] = "degraded";
            root["checks"]!.AsArray().Add(new JsonObject { ["id"] = "future-check", ["status"] = "pass", ["message"] = "new", ["severity"] = 3 });
            root["checks"]!.AsArray().Add(new JsonObject { ["id"] = "../../etc", ["status"] = "WARN" });
            root["extra"] = new JsonObject { ["nested"] = new JsonArray(1, 2) };
            root["metadata"]!["newField"] = "ignored";
            root["checks"]![0]!["extra"] = true;
        });

        Assert.Equal(7, report.Checks.Count);
        Assert.Equal(HealthStatus.Unknown, report.Checks[2].Status);
        Assert.Equal("routing", report.Checks[2].Id);
        Assert.Equal(HealthStatus.Pass, report.Checks[0].Status);

        Assert.Equal("future-check", report.Checks[5].Id);
        Assert.False(report.Checks[5].IsKnownCheck);
        Assert.Equal(HealthStatus.Pass, report.Checks[5].Status);

        // SEC-11: an id that fails the name rule is not echoed; statuses match exactly, so WARN is unknown.
        Assert.Equal(HealthCheck.UnknownId, report.Checks[6].Id);
        Assert.Equal(HealthStatus.Unknown, report.Checks[6].Status);
        Assert.Null(report.Checks[6].Message);
    }

    [Fact]
    public void AnUnknownTopLevelStatusLeavesOverallUnknown()
    {
        var report = Mutated(root => root["status"] = "partial");

        Assert.Null(report.OverallPass);
        Assert.Equal(5, report.Checks.Count);
    }

    [Theory]
    [InlineData("""{"schema":"squad-health/v2","checks":[]}""", "schema")]
    [InlineData("""{"checks":[]}""", "schema")]
    [InlineData("""{"schema":"squad-health/v1"}""", "list of checks")]
    [InlineData("""{"schema":"squad-health/v1","checks":{}}""", "list of checks")]
    [InlineData("""[1,2]""", "not a JSON object")]
    [InlineData("""{"schema":"squad-health/v1","checks":[]""", "not valid JSON")]
    [InlineData("""{"schema":"squad-health/v1","checks":[],}""", "not valid JSON")]
    [InlineData("// comment\n{\"schema\":\"squad-health/v1\",\"checks\":[]}", "not valid JSON")]
    [InlineData("", "not valid JSON")]
    [InlineData("squad: command failed", "not valid JSON")]
    public void AnUnreadableReportIsRefusedWithAFixedReason(string json, string expected)
    {
        var report = HealthReportParser.Parse(Encoding.UTF8.GetBytes(json), out var problem);

        Assert.Null(report);
        Assert.Contains(expected, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void TheProblemNeverQuotesTheInput()
    {
        const string Sentinel = "/Users/secret/SENTINEL";
        foreach (var json in new[] { $$"""{"schema":"{{Sentinel}}","checks":[]}""", Sentinel, $$"""{"schema":"squad-health/v1","checks":"{{Sentinel}}"}""" })
        {
            Assert.Null(HealthReportParser.Parse(Encoding.UTF8.GetBytes(json), out var problem));
            Assert.DoesNotContain("SENTINEL", problem, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AReportOverTheSizeCapIsRefusedBeforeParsing()
    {
        var bytes = new byte[HealthReportParser.MaxReportBytes + 1];

        Assert.Null(HealthReportParser.Parse(bytes, out var problem));
        Assert.Contains("larger than 1 MiB", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void DeepNestingIsRefused()
    {
        var deep = new string('[', 32) + new string(']', 32);
        var json = $$"""{"schema":"squad-health/v1","checks":[],"extra":{{deep}}}""";

        Assert.Null(HealthReportParser.Parse(Encoding.UTF8.GetBytes(json), out var problem));
        Assert.Contains("not valid JSON", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void InvalidUtf8IsRefused()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"schema":"squad-health/v1","checks":[{"id":"team","status":"pass","message":"XX"}]}""");
        var at = Array.IndexOf(bytes, (byte)'X');
        bytes[at] = 0xC3;
        bytes[at + 1] = 0x28;

        Assert.Null(HealthReportParser.Parse(bytes, out var problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void AByteOrderMarkIsAccepted()
    {
        var bytes = File.ReadAllBytes(FixturePath("health/pass.json"));

        var report = HealthReportParser.Parse([0xEF, 0xBB, 0xBF, .. bytes], out _);

        Assert.NotNull(report);
    }

    [Fact]
    public void ChecksAndDiagnosticsAreCappedAndNonObjectEntriesSkipped()
    {
        var report = Mutated(root =>
        {
            var checks = root["checks"]!.AsArray();
            checks.Insert(0, "not an object");
            checks.Insert(0, 42);
            for (var i = 0; i < HealthReportParser.MaxChecks + 10; i++)
            {
                checks.Add(new JsonObject { ["id"] = "c" + i, ["status"] = "pass" });
            }

            var diagnostics = new JsonArray();
            for (var i = 0; i < HealthReportParser.MaxDiagnostics + 10; i++)
            {
                diagnostics.Add(JsonValue.Create(i));
                diagnostics.Add("d" + i);
            }

            diagnostics.Add("last");
            checks[2]!["diagnostics"] = diagnostics;
        });

        Assert.Equal(HealthReportParser.MaxChecks, report.Checks.Count);
        Assert.Equal("team", report.Checks[0].Id);
        Assert.Equal(HealthReportParser.MaxDiagnostics, report.Checks[0].Diagnostics.Count);
        Assert.All(report.Checks[0].Diagnostics, diagnostic => Assert.StartsWith("d", diagnostic, StringComparison.Ordinal));
    }

    /// <summary>SEC-10: control, line-break and bidirectional characters in messages are shown as visible escapes.</summary>
    [Fact]
    [Trait("Security", "SEC-10")]
    public void MessagesAndDiagnosticsAreInDisplayForm()
    {
        var report = Mutated(root =>
        {
            root["checks"]![0]!["message"] = "ok\u202Egnp.exe\nnext\u0000\u001B[31m";
            root["checks"]![0]!["diagnostics"] = new JsonArray("tab\there", "zero\u200Bwidth");
        });

        var check = report.Checks[0];
        Assert.Equal("ok\\u{202E}gnp.exe\\nnext\\u{0000}\\u{001B}[31m", check.Message);
        Assert.Equal(["tab\\there", "zero\\u{200B}width"], check.Diagnostics);
        Assert.DoesNotContain(check.Message!, char.IsControl);
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void LongMessagesAreShortened()
    {
        var report = Mutated(root => root["checks"]![0]!["message"] = new string('a', HealthReportParser.MaxTextLength * 4));

        Assert.Equal(new string('a', HealthReportParser.MaxTextLength) + "…", report.Checks[0].Message);
    }

    /// <summary>SEC-11: a state backend name that fails the name rule is dropped; so is a version.</summary>
    [Theory]
    [InlineData("../../x")]
    [InlineData("local\n")]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("-local")]
    [Trait("Security", "SEC-11")]
    public void AnInvalidStateBackendOrVersionIsDropped(string value)
    {
        var report = Mutated(root =>
        {
            root["metadata"]!["stateBackend"] = value;
            root["metadata"]!["cliVersion"] = value;
        });

        Assert.Null(report.Metadata.StateBackend);
        Assert.Null(report.CliVersion);
    }

    [Fact]
    [Trait("Security", "SEC-11")]
    public void A65CharacterBackendNameIsDropped()
    {
        var report = Mutated(root => root["metadata"]!["stateBackend"] = new string('a', 65));

        Assert.Null(report.Metadata.StateBackend);
    }

    [Fact]
    public void ResolvedPathsWithControlCharactersOrOverTheCapAreDropped()
    {
        var report = Mutated(root =>
        {
            root["metadata"]!["resolvedTeamRoot"] = "/workspace/a\u0000/../etc";
            root["metadata"]!["resolvedSquadDir"] = "/" + new string('a', HealthReportParser.MaxPathLength);
        });

        Assert.Null(report.Metadata.ResolvedTeamRoot);
        Assert.Null(report.Metadata.ResolvedSquadDir);
    }

    [Fact]
    public void MissingOrWrongTypedMetadataGivesEmptyMetadata()
    {
        Assert.Equal(new HealthMetadata(null, null, null), Mutated(root => root.Remove("metadata")).Metadata);
        Assert.Equal(new HealthMetadata(null, null, null), Mutated(root => root["metadata"] = "local").Metadata);
        Assert.Equal(new HealthMetadata(null, null, null), Mutated(root =>
        {
            root["metadata"]!["stateBackend"] = 1;
            root["metadata"]!["resolvedTeamRoot"] = new JsonArray();
            root["metadata"]!["resolvedSquadDir"] = null;
        }).Metadata);
    }

    [Theory]
    [InlineData("2.0.0\n", "2.0.0")]
    [InlineData("2.0.0", "2.0.0")]
    [InlineData("squad 2.1.0-preview.3\r\nmore", "2.1.0-preview.3")]
    [InlineData("", null)]
    [InlineData("not a version", null)]
    [InlineData("2.0.0/../../x", null)]
    [InlineData("\u001B[31m2.0.0", null)]
    [Trait("Security", "SEC-11")]
    public void TheVersionLineIsValidatedBeforeItIsKept(string stdout, string? expected) =>
        Assert.Equal(expected, HealthReportParser.ParseVersion(Encoding.UTF8.GetBytes(stdout)));

    private static HealthReport Mutated(Action<JsonObject> change)
    {
        var root = JsonNode.Parse(File.ReadAllText(FixturePath("health/pass.json")))!.AsObject();
        change(root);
        var report = HealthReportParser.Parse(Encoding.UTF8.GetBytes(root.ToJsonString()), out var problem);
        Assert.True(report is not null, problem);
        return report;
    }
}

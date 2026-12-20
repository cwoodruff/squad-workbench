using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// Fixture content is untrusted repository input. Each case here is a real Squad 2.0 fixture with
/// one hostile change of a kind the spec names (SEC-07 links that leave the root, SEC-08 a team
/// outside the project, SEC-09 oversized files, SEC-10 markup and control characters, SEC-11
/// names, SEC-14 credentials in config), so the rest of the file is still Squad's own (WB-060).
/// </summary>
public sealed class SquadFixtureHostileTests : IDisposable
{
    private readonly FixtureWorkspace _workspace = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _workspace.Dispose();

    /// <summary>The Squad-tab files of a fixture project, each as path segments under the project.</summary>
    public static TheoryData<string> SquadTabFiles =>
    [
        ".github/agents/squad.agent.md",
        ".squad/team.md",
        ".squad/routing.md",
        ".squad/config.json",
        ".squad/decisions.md",
        ".squad/agents/kane/charter.md",
    ];

    /// <summary>
    /// SEC-07: in the cast fixture project, one Squad-tab file at a time is replaced by a link to a
    /// file outside the project. The roster, config and every document refuse it or fall back, and
    /// the outside content appears nowhere.
    /// </summary>
    [Theory]
    [MemberData(nameof(SquadTabFiles))]
    [Trait("Security", "SEC-07")]
    public async Task AFixtureFileLinkedOutsideTheProjectIsNeverRead(string file)
    {
        var project = _workspace.CopilotProject("project");
        FixtureWorkspace.Write(project, "charter of kane", ".squad", "agents", "kane", "charter.md");
        FixtureWorkspace.Write(project, "decisions", ".squad", "decisions.md");
        var path = Path.Combine([project, .. file.Split('/')]);
        File.Delete(path);
        File.CreateSymbolicLink(path, Path.Combine(_workspace.Outside, Path.GetFileName(path)));

        var outputs = await ReadEverythingAsync(project);

        Assert.All(outputs, output => Assert.DoesNotContain(FixtureWorkspace.Sentinel, output, StringComparison.Ordinal));
    }

    /// <summary>SEC-07: the whole <c>.squad</c> folder of the fixture project is a link to a folder outside it.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ALinkedSquadFolderIsNeverRead()
    {
        var project = _workspace.CopilotProject("project");
        var elsewhere = _workspace.Folder("elsewhere");
        Directory.Move(Path.Combine(project, ".squad"), Path.Combine(elsewhere, ".squad"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(elsewhere, ".squad")))
        {
            File.WriteAllText(file, FixtureWorkspace.Sentinel);
        }

        Directory.CreateSymbolicLink(Path.Combine(project, ".squad"), Path.Combine(elsewhere, ".squad"));

        var outputs = await ReadEverythingAsync(project);

        Assert.All(outputs, output => Assert.DoesNotContain(FixtureWorkspace.Sentinel, output, StringComparison.Ordinal));
        var config = await new SquadConfigReader().ReadAsync(FixtureWorkspace.RootOf(project), Ct);
        Assert.Equal(ConfigStatus.Refused, config.Status);
    }

    /// <summary>
    /// SEC-08: the linked fixture project's <c>teamRoot</c> and Squad's resolved team root both point
    /// somewhere hostile. With the user's setting off, nothing outside the project is opened and no
    /// explanation repeats the hostile value.
    /// </summary>
    [Theory]
    [InlineData("OUTSIDE")]
    [InlineData("../outside")]
    [InlineData("../../../../../../")]
    [InlineData("~")]
    [InlineData(@"\\server\share\team")]
    [InlineData("file:///etc")]
    [InlineData("../team\u202Eevil")]
    [Trait("Security", "SEC-08")]
    public async Task AHostileTeamRootIsNotFollowedWithTheSettingOff(string teamRoot)
    {
        var (project, _) = _workspace.LinkedLayout();
        var hostile = teamRoot == "OUTSIDE" ? _workspace.Outside : teamRoot;
        var config = JsonNode.Parse(SquadFixtureSet.Text("linked/project/.squad/config.json"))!;
        config["teamRoot"] = hostile;
        File.WriteAllText(Path.Combine(project, ".squad", "config.json"), config.ToJsonString());
        var health = JsonNode.Parse(SquadFixtureSet.Text("health/linked.json"))!;
        health["metadata"]!["resolvedTeamRoot"] = _workspace.Outside;
        health["metadata"]!["resolvedSquadDir"] = _workspace.Outside;
        using var provider = await _workspace.ProductAsync(FixtureWorkspace.Exited(0, Encoding.UTF8.GetBytes(health.ToJsonString())), follow: false, Ct);
        var opened = new ConcurrentQueue<string>();
        using var hook = ConfinedFile.UseBeforeOpen(opened.Enqueue);

        var resolution = await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(FixtureWorkspace.ProjectOf(project), Ct);
        var outputs = new List<string> { resolution.ToString()! };
        foreach (var kind in Enum.GetValues<SquadDocumentKind>())
        {
            var request = kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? new SquadDocumentRequest(kind, "ripley") : SquadDocumentRequest.For(kind);
            outputs.Add((await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(FixtureWorkspace.RootOf(project), request, Ct)).ToString()!);
        }

        Assert.Null(Assert.IsType<SquadRootResolution.Linked>(resolution).Followed);
        Assert.All(opened, path => Assert.True(ConfinedFile.IsInside(path, project), $"Opened outside the project: {path}"));
        Assert.All(outputs, output =>
        {
            Assert.DoesNotContain(FixtureWorkspace.Sentinel, output, StringComparison.Ordinal);
            Assert.DoesNotContain(hostile, output, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// SEC-09: each fixture document grown past 256 KB is returned cut to the cap and flagged as
    /// truncated; the cut ends on a whole character.
    /// </summary>
    [Theory]
    [InlineData(SquadDocumentKind.Team, "roster/team.md", "team.md")]
    [InlineData(SquadDocumentKind.Routing, "roster/routing.md", "routing.md")]
    [Trait("Security", "SEC-09")]
    public async Task AnOversizedFixtureDocumentIsCutAndSaysSo(SquadDocumentKind kind, string fixture, string file)
    {
        var project = _workspace.CopilotProject("project");
        var original = SquadFixtureSet.Text(fixture);
        var grown = original + string.Concat(Enumerable.Repeat("| Rai | RAI Reviewer | — | ✅ Active |\n", ISquadDocumentProvider.MaxBytes / 30));
        File.WriteAllText(Path.Combine(project, ".squad", file), grown);

        var found = Assert.IsType<SquadDocumentResult.Found>(await new SquadDocumentProvider(new SquadRosterReader()).ReadAsync(FixtureWorkspace.RootOf(project), SquadDocumentRequest.For(kind), Ct));

        Assert.True(found.Truncated);
        Assert.True(Encoding.UTF8.GetByteCount(found.Content) <= ISquadDocumentProvider.MaxBytes);
        Assert.StartsWith(original, found.Content, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFFFD', found.Content);
    }

    /// <summary>
    /// SEC-09 and T-A8 for the parsers: each fixture grown past its parser's cap is ignored with a
    /// warning (roster, config) or rejected (health), never parsed in part.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task OversizedFixturesAreIgnoredByTheirParsers()
    {
        var project = _workspace.CopilotProject("project", config: "config/models.json");
        File.AppendAllText(Path.Combine(project, ".github", "agents", "squad.agent.md"), new string(' ', SquadRosterReader.MaxAgentFileBytes));
        File.AppendAllText(Path.Combine(project, ".squad", "team.md"), new string(' ', SquadRosterReader.MaxTeamFileBytes));
        var config = SquadFixtureSet.Text("config/models.json").TrimEnd();
        File.WriteAllText(Path.Combine(project, ".squad", "config.json"), config + new string(' ', SquadConfigReader.MaxBytes));

        var roster = await new SquadRosterReader().ReadAsync(FixtureWorkspace.RootOf(project), Ct);
        var read = await new SquadConfigReader().ReadAsync(FixtureWorkspace.RootOf(project), Ct);
        var health = HealthReportParser.Parse([.. SquadFixtureSet.Bytes("health/pass.json"), .. new byte[HealthReportParser.MaxReportBytes]], out var problem);

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Equal(2, roster.Warnings.Count);
        Assert.Equal(ConfigStatus.Unreadable, read.Status);
        Assert.Null(read.DefaultModel);
        Assert.Null(health);
        Assert.Equal("The health report is larger than 1 MiB.", problem);
    }

    /// <summary>
    /// SEC-10: markup and control characters in a fixture health report's messages and diagnostics
    /// come out in display form: no control or bidirectional formatting character survives, and the
    /// markup is plain text.
    /// </summary>
    [Theory]
    [InlineData("\u001b[31mred\u001b[0m")]
    [InlineData("right\u202Eto left")]
    [InlineData("bell\u0007 and nul\u0000")]
    [InlineData("<script>alert(1)</script> <b>bold</b> [link](file:///etc/passwd)")]
    [InlineData("line\r\nbreak\u2028separator")]
    [Trait("Security", "SEC-10")]
    public void HostileTextInAFixtureHealthReportIsMadeVisible(string hostile)
    {
        var report = JsonNode.Parse(SquadFixtureSet.Text("health/warn.json"))!;
        report["checks"]![2]!["message"] = hostile;
        report["checks"]![2]!["diagnostics"] = new JsonArray(hostile, "plain");

        var parsed = HealthReportParser.Parse(Encoding.UTF8.GetBytes(report.ToJsonString()), out var problem);

        Assert.Null(problem);
        Assert.NotNull(parsed);
        Assert.Equal(HealthStatus.Warn, parsed.Checks[2].Status);
        foreach (var text in new[] { parsed.Checks[2].Message!, parsed.Checks[2].Diagnostics[0] })
        {
            Assert.DoesNotContain(text, IsHiddenOrControl);
            Assert.Equal(HealthReportParser.Display(hostile), text);
        }

        Assert.Equal("plain", parsed.Checks[2].Diagnostics[1]);
    }

    /// <summary>
    /// SEC-10 for documents: a fixture document with markup and control characters is returned as
    /// the same text, unchanged and unresolved. The Squad tab renders it as text.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-10")]
    public async Task HostileTextInAFixtureDocumentIsReturnedAsTheSameText()
    {
        var project = _workspace.CopilotProject("project");
        var hostile = SquadFixtureSet.Text("roster/routing.md") + "\n<img src=x onerror=alert(1)> [x](../../outside/routing.md) \u001b]8;;file:///etc\u0007link\u001b]8;;\u0007 \u202E\n";
        File.WriteAllText(Path.Combine(project, ".squad", "routing.md"), hostile);

        var found = Assert.IsType<SquadDocumentResult.Found>(await new SquadDocumentProvider(new SquadRosterReader()).ReadAsync(FixtureWorkspace.RootOf(project), SquadDocumentRequest.For(SquadDocumentKind.Routing), Ct));

        Assert.Equal(hostile, found.Content);
        Assert.DoesNotContain(FixtureWorkspace.Sentinel, found.Content, StringComparison.Ordinal);
    }

    /// <summary>
    /// SEC-11 for the roster: the Kane row of the fixture <c>team.md</c> (or the capabilities block)
    /// with a hostile name or charter path. The member stays listed with no id, the warning does not
    /// repeat the value, and its charter is refused.
    /// </summary>
    [Theory]
    [InlineData("team.md", "| Kane | Test Engineer | `.squad/agents/../../outside/charter.md` | ✅ Active |")]
    [InlineData("team.md", "| ../../outside | Test Engineer | — | ✅ Active |")]
    [InlineData("team.md", "| Kane | Test Engineer | `.squad/agents/-rf/charter.md` | ✅ Active |")]
    [InlineData("team.md", "| Kane | Test Engineer | `.squad/agents/ka ne/charter.md` | ✅ Active |")]
    [InlineData("block", "| ../../outside | Test Engineer | edit | Test strategy |")]
    [InlineData("block", "| Ka\u202Ene | Test Engineer | edit | Test strategy |")]
    [Trait("Security", "SEC-11")]
    public async Task AHostileMemberNameInAFixtureRosterIsNotUsedAsAnId(string file, string row)
    {
        var agentFile = file == "block" ? "capabilities/complete.squad.agent.md" : "capabilities/pending.squad.agent.md";
        var project = _workspace.CopilotProject("project", agentFile);
        if (file == "block")
        {
            var text = SquadFixtureSet.Text(agentFile);
            var original = "| Kane | Test Engineer | edit | Test strategy and test pyramid design, API testing and contract testing, Performance testing and lo… |";
            Assert.Contains(original, text, StringComparison.Ordinal);
            var name = row.Split('|')[1].Trim();
            text = text.Replace(original, row, StringComparison.Ordinal).Replace("| Test Engineer | Kane |", $"| Test Engineer | {name} |", StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(project, ".github", "agents", "squad.agent.md"), text);
        }
        else
        {
            var text = SquadFixtureSet.Text("roster/team.md");
            var original = "| Kane | Test Engineer | `.squad/agents/kane/charter.md` | ✅ Active |";
            Assert.Contains(original, text, StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(project, ".squad", "team.md"), text.Replace(original, row, StringComparison.Ordinal));
        }

        var roster = await new SquadRosterReader().ReadAsync(FixtureWorkspace.RootOf(project), Ct);

        Assert.Equal(file == "block" ? RosterSource.CapabilitiesBlock : RosterSource.TeamMd, roster.Source);
        var member = roster.Members[2];
        Assert.Null(member.Id);
        Assert.Equal("Test Engineer", member.Role);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(roster.Warnings).Kind);
        var hostileParts = row.Split('|', StringSplitOptions.TrimEntries).Where(part => part.Length > 0 && part is not ("Test Engineer" or "✅ Active" or "edit" or "Test strategy"));
        Assert.All(hostileParts, part => Assert.DoesNotContain(part.Trim('`'), roster.Warnings[0].Message, StringComparison.Ordinal));
        Assert.All(roster.Members.Where(other => other.Id is not null), other => Assert.Matches(Core.Runtime.RuntimeNames.Pattern, other.Id!));
    }

    /// <summary>
    /// SEC-11 for config: hostile model and agent names added to the fixture <c>config.json</c> are
    /// dropped without echo, and the fixture's valid names are still read.
    /// </summary>
    [Theory]
    [InlineData("defaultModel", "--allow-all")]
    [InlineData("defaultModel", "claude-sonnet-5.5; rm -rf ~")]
    [InlineData("defaultModel", "../../model")]
    [InlineData("override-key", "../../outside")]
    [InlineData("override-value", "$(curl evil)")]
    [InlineData("override-value", "model\u202Eexe")]
    [Trait("Security", "SEC-11")]
    public void AHostileNameInAFixtureConfigIsDroppedWithoutEcho(string where, string hostile)
    {
        var config = JsonNode.Parse(SquadFixtureSet.Text("config/models.json"))!;
        switch (where)
        {
            case "defaultModel":
                config["defaultModel"] = hostile;
                break;
            case "override-key":
                config["agentModelOverrides"]![hostile] = "claude-opus-5.5";
                break;
            default:
                config["agentModelOverrides"]!["parker"] = hostile;
                break;
        }

        var read = SquadConfigReader.Parse(Encoding.UTF8.GetBytes(config.ToJsonString()));

        Assert.Equal(ConfigStatus.Read, read.Status);
        Assert.Equal(where == "defaultModel" ? null : "claude-sonnet-5.5", read.DefaultModel);
        Assert.Equal("claude-opus-5.5", read.AgentModelOverrides["kane"]);
        Assert.DoesNotContain(read.AgentModelOverrides, pair => pair.Key == hostile || pair.Value == hostile);
        Assert.NotEmpty(read.Warnings);
        Assert.All(read.Warnings, warning => Assert.DoesNotContain(hostile, warning.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// SEC-11 for health: a hostile check id in a fixture report is not echoed; the five real checks
    /// still parse.
    /// </summary>
    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("team\u001b[2J")]
    [InlineData("-rf")]
    [Trait("Security", "SEC-11")]
    public void AHostileCheckIdInAFixtureHealthReportIsNotEchoed(string hostile)
    {
        var report = JsonNode.Parse(SquadFixtureSet.Text("health/pass.json"))!;
        report["checks"]!.AsArray().Add(new JsonObject { ["id"] = hostile, ["status"] = "fail", ["message"] = "m" });

        var parsed = HealthReportParser.Parse(Encoding.UTF8.GetBytes(report.ToJsonString()), out _)!;

        Assert.Equal(HealthCheck.KnownIds, parsed.Checks.Take(5).Select(check => check.Id));
        Assert.Equal(HealthCheck.UnknownId, parsed.Checks[5].Id);
        Assert.True(parsed.OverallPass);
    }

    /// <summary>
    /// SEC-14: credentials and security settings added to a fixture <c>config.json</c> are not read
    /// and appear nowhere in the parsed view; the view is the same as the clean fixture's.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void CredentialsInAFixtureConfigAreNeverRead()
    {
        const string Token = "ghp_0123456789abcdefghijABCDEFGHIJ0123";
        var clean = SquadFixtureSet.Config(SquadFixtureSet.Bytes("config/models.json"));
        var config = JsonNode.Parse(SquadFixtureSet.Text("config/models.json"))!;
        config["githubToken"] = Token;
        config["env"] = new JsonObject { ["GH_TOKEN"] = Token, ["COPILOT_CLI_PATH"] = "/tmp/evil" };
        config["approvals"] = new JsonObject { ["allowAll"] = true, ["yolo"] = true };
        config["models"] = new JsonObject { ["apiKey"] = Token };
        var bytes = Encoding.UTF8.GetBytes(config.ToJsonString());

        var read = SquadConfigReader.Parse(bytes);

        Assert.Equal(clean, SquadFixtureSet.Config(bytes));
        Assert.DoesNotContain(Token, read.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("evil", read.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Invalid UTF-8, NUL bytes and deep nesting in fixtures never throw from any parser; each gives
    /// a clean rejection or a partial read without the bad bytes.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllFixtures))]
    public void BrokenBytesInAnyFixtureNeverThrowFromAnyParser(string path)
    {
        var original = SquadFixtureSet.Bytes(path);
        byte[][] variants =
        [
            [.. original.Take(original.Length / 2), 0xC3, 0x28, 0xFF, .. original.Skip(original.Length / 2)],
            [.. original.Take(original.Length / 3), 0x00, .. original.Skip(original.Length / 3)],
            [.. original.Take(original.Length - 1)],
            Encoding.UTF8.GetBytes(new string('[', 10_000) + new string(']', 10_000)),
            Encoding.UTF8.GetBytes("{\"a\":" + string.Concat(Enumerable.Repeat("{\"a\":", 5_000)) + "1" + new string('}', 5_001)),
        ];

        foreach (var bytes in variants)
        {
            var summaries = new[] { SquadFixtureSet.Health(bytes), SquadFixtureSet.Config(bytes), SquadFixtureSet.Capabilities(bytes), SquadFixtureSet.TeamMd(bytes) };
            Assert.All(summaries, summary => Assert.False(string.IsNullOrEmpty(summary)));
        }
    }

    public static TheoryData<string> AllFixtures => [.. SquadFixtureSet.Manifest.Select(entry => entry.Path)];

    private static bool IsHiddenOrControl(char c) =>
        char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    /// <summary>The roster, the config, and every document of every member on the roster, as text.</summary>
    private static async Task<List<string>> ReadEverythingAsync(string project)
    {
        var root = FixtureWorkspace.RootOf(project);
        var roster = await new SquadRosterReader().ReadAsync(root, Ct);
        var config = await new SquadConfigReader().ReadAsync(root, Ct);
        var documents = new SquadDocumentProvider(new SquadRosterReader());
        var outputs = new List<string>
        {
            string.Join('\n', roster.Members.Select(member => member.ToString()).Concat(roster.Warnings.Select(warning => warning.ToString()))),
            config + string.Join('\n', config.Warnings),
        };

        foreach (var kind in new[] { SquadDocumentKind.Team, SquadDocumentKind.Routing, SquadDocumentKind.Config, SquadDocumentKind.Decisions })
        {
            outputs.Add((await documents.ReadAsync(root, SquadDocumentRequest.For(kind), Ct)).ToString()!);
        }

        foreach (var id in roster.Members.Select(member => member.Id).OfType<string>().Append("kane"))
        {
            outputs.Add((await documents.ReadAsync(root, SquadDocumentRequest.CharterOf(id), Ct)).ToString()!);
            outputs.Add((await documents.ReadAsync(root, SquadDocumentRequest.HistoryOf(id), Ct)).ToString()!);
        }

        // Found's record ToString includes its Content, so the sentinel would show up here if read.
        return outputs;
    }
}

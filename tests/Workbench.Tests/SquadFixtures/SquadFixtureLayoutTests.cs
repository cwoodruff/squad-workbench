using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core.Health;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// The Squad 2.0 fixtures laid out as Squad wrote them and read through the product's own services
/// (WB-060): health through the runner, documents, state backends and the linked layout.
/// </summary>
public sealed class SquadFixtureLayoutTests : IDisposable
{
    private const string StaleDecision = "STALE-WORKING-TREE-DECISION-0c1d";

    private readonly FixtureWorkspace _workspace = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _workspace.Dispose();

    public static TheoryData<string> HealthReports =>
        [.. SquadFixtureSet.Manifest.Where(entry => entry.ExitCode is not null).Select(entry => entry.Path)];

    /// <summary>
    /// Health: each report, printed with the exit code Squad gave it (fixtures.json), is a result
    /// through the health runner, with the same checks as parsing the file. Exit 1 with a valid
    /// report is not an outage (spec 2.14).
    /// </summary>
    [Theory]
    [MemberData(nameof(HealthReports))]
    public async Task EachHealthReportIsAResultThroughTheRunnerWithItsCapturedExitCode(string fixture)
    {
        var entry = SquadFixtureSet.Manifest.Single(item => item.Path == fixture);
        var project = _workspace.Folder("project");
        var expected = HealthReportParser.Parse(SquadFixtureSet.Bytes(fixture), out _)!;
        using var provider = await _workspace.ProductAsync(FixtureWorkspace.Exited(entry.ExitCode!.Value, _workspace.HealthOutput(fixture)), follow: false, Ct);

        var result = await provider.GetRequiredService<ISquadHealthRunner>().RunAsync(project, Ct);

        Assert.True(result.Available, result.UnavailableReason);
        Assert.Equal("2.0.0", result.SquadVersion);
        Assert.Equal(expected.OverallPass, result.OverallPass);
        Assert.Equal(expected.Checks.Select(check => (check.Id, check.Status)), result.Checks.Select(check => (check.Id, check.Status)));
        Assert.Equal(expected.Metadata.StateBackend, result.Metadata?.StateBackend);
        Assert.Equal(entry.ExitCode == 0, result.OverallPass);
    }

    /// <summary>
    /// Documents: a cast Copilot project built from the fixtures. Each team document is the fixture
    /// file exactly; a document Squad did not write is absent, not an error.
    /// </summary>
    [Fact]
    public async Task EachTeamDocumentOfTheCastProjectIsTheFixtureFile()
    {
        var project = _workspace.CopilotProject("project");
        var documents = new SquadDocumentProvider(new SquadRosterReader());
        var root = FixtureWorkspace.RootOf(project);

        foreach (var (kind, fixture) in new[] { (SquadDocumentKind.Team, "roster/team.md"), (SquadDocumentKind.Routing, "roster/routing.md"), (SquadDocumentKind.Config, "config/models.json") })
        {
            var found = Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(root, SquadDocumentRequest.For(kind), Ct));
            Assert.Equal(SquadFixtureSet.Text(fixture), found.Content);
            Assert.False(found.Truncated);
        }

        Assert.Same(SquadDocumentResult.Absent.Instance, await documents.ReadAsync(root, SquadDocumentRequest.For(SquadDocumentKind.Decisions), Ct));
    }

    /// <summary>
    /// Documents and the roster together: the complete block lists only the three cast specialists,
    /// so a built-in such as Rai is not on the roster; with the pending block the roster falls back
    /// to <c>team.md</c>, which lists Rai. A member's charter is read from its own folder.
    /// </summary>
    [Theory]
    [InlineData("capabilities/complete.squad.agent.md", "CapabilitiesBlock", "ripley,parker,kane", false)]
    [InlineData("capabilities/pending.squad.agent.md", "TeamMd", "ripley,parker,kane,scribe,ralph,rai,fact-checker", true)]
    public async Task TheAgentFileDecidesWhichMembersHaveDocuments(string agentFile, string source, string ids, bool raiOnRoster)
    {
        var project = _workspace.CopilotProject("project", agentFile);
        foreach (var id in new[] { "kane", "rai" })
        {
            FixtureWorkspace.Write(project, $"charter of {id}", ".squad", "agents", id, "charter.md");
        }

        var roster = await new SquadRosterReader().ReadAsync(FixtureWorkspace.RootOf(project), Ct);
        var documents = new SquadDocumentProvider(new SquadRosterReader());

        Assert.Equal(source, roster.Source.ToString());
        Assert.Equal(ids, string.Join(',', roster.Members.Select(member => member.Id)));
        Assert.Empty(roster.Warnings);
        var kane = Assert.IsType<SquadDocumentResult.Found>(await documents.ReadAsync(FixtureWorkspace.RootOf(project), SquadDocumentRequest.CharterOf("kane"), Ct));
        Assert.Equal("charter of kane", kane.Content);
        var rai = await documents.ReadAsync(FixtureWorkspace.RootOf(project), SquadDocumentRequest.CharterOf("rai"), Ct);
        if (raiOnRoster)
        {
            Assert.Equal("charter of rai", Assert.IsType<SquadDocumentResult.Found>(rai).Content);
        }
        else
        {
            Assert.Equal(SquadDocumentRefusal.NotOnRoster, Assert.IsType<SquadDocumentResult.Refused>(rai).Reason);
        }
    }

    /// <summary>
    /// Backends: each config fixture with the health report from the same capture (or with no Squad
    /// CLI), through the product. Decisions from the working tree are shown only when the backend is
    /// local. Health wins over config when both answer (decision 1f), which the external-stub
    /// capture shows: health says local, config says external-stub.
    /// </summary>
    [Theory]
    [InlineData("config/default-copilot.json", "health/pass.json", null)]
    [InlineData("config/state-local.json", "health/state-local.json", null)]
    [InlineData("config/state-orphan.json", "health/state-orphan.json", "orphan")]
    [InlineData("config/state-two-layer.json", "health/state-two-layer.json", "two-layer")]
    [InlineData("config/state-external-stub.json", "health/state-external-stub.json", null)]
    [InlineData("config/default-copilot.json", null, null)]
    [InlineData("config/state-local.json", null, null)]
    [InlineData("config/state-orphan.json", null, "orphan")]
    [InlineData("config/state-two-layer.json", null, "two-layer")]
    [InlineData("config/state-external-stub.json", null, "external-stub")]
    public async Task DecisionsAreShownOnlyForALocalBackend(string config, string? health, string? storedOn)
    {
        var project = _workspace.CopilotProject("project", config: config);
        FixtureWorkspace.Write(project, StaleDecision, ".squad", "decisions.md");
        var entry = health is null ? null : SquadFixtureSet.Manifest.Single(item => item.Path == health);
        using var provider = await _workspace.ProductAsync(
            entry is null ? null : FixtureWorkspace.Exited(entry.ExitCode!.Value, _workspace.HealthOutput(entry.Path)), follow: false, Ct);

        var result = await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(FixtureWorkspace.RootOf(project), SquadDocumentRequest.For(SquadDocumentKind.Decisions), Ct);

        if (storedOn is null)
        {
            Assert.Equal(StaleDecision, Assert.IsType<SquadDocumentResult.Found>(result).Content);
        }
        else
        {
            var stored = Assert.IsType<SquadDocumentResult.StoredOnBackend>(result);
            Assert.Equal(storedOn, stored.BackendName);
            Assert.DoesNotContain(StaleDecision, stored.Explanation, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Linked layout, as <c>linked/tree.txt</c> records it: the project has its own config and agent
    /// file but no roster, routing, charters or casting (spec 2.14); the team has them. The layout
    /// fixtures this suite copies are all in the listing.
    /// </summary>
    [Fact]
    public void TheLinkedTreeShowsAProjectWithNoTeamOfItsOwn()
    {
        var tree = SquadFixtureSet.Text("linked/tree.txt").ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

        foreach (var own in new[] { ".squad/team.md", ".squad/routing.md", ".squad/agents", ".squad/casting" })
        {
            Assert.DoesNotContain("project/" + own, tree);
            Assert.Contains("team/" + own, tree);
        }

        foreach (var fixture in SquadFixtureSet.Manifest.Select(entry => entry.Path).Where(path => path.StartsWith("linked/project/", StringComparison.Ordinal) || path.StartsWith("linked/team/", StringComparison.Ordinal)))
        {
            Assert.Contains(fixture["linked/".Length..], tree);
        }
    }

    /// <summary>
    /// Linked layout with the user's setting off (SEC-08): the root is linked and not followed, every
    /// document says so, the roster is the project's own empty block, and no file outside the project
    /// is opened.
    /// </summary>
    [Fact]
    public async Task WithTheSettingOffTheLinkedFixtureProjectIsReadOnlyInsideItself()
    {
        var (project, team) = _workspace.LinkedLayout();
        FixtureWorkspace.Write(team, FixtureWorkspace.Sentinel, ".squad", "decisions.md");
        using var provider = await _workspace.ProductAsync(FixtureWorkspace.Exited(0, _workspace.HealthOutput("health/linked.json")), follow: false, Ct);
        var opened = new ConcurrentQueue<string>();
        using var hook = ConfinedFile.UseBeforeOpen(opened.Enqueue);

        var resolution = await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(FixtureWorkspace.ProjectOf(project), Ct);
        var roster = await provider.GetRequiredService<ISquadRosterReader>().ReadAsync(FixtureWorkspace.RootOf(project), Ct);
        var documents = new List<SquadDocumentResult>();
        foreach (var kind in Enum.GetValues<SquadDocumentKind>())
        {
            var request = kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? new SquadDocumentRequest(kind, "ripley") : SquadDocumentRequest.For(kind);
            documents.Add(await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(FixtureWorkspace.RootOf(project), request, Ct));
        }

        Assert.Null(Assert.IsType<SquadRootResolution.Linked>(resolution).Followed);
        Assert.Equal(RosterSource.CapabilitiesBlock, roster.Source);
        Assert.Empty(roster.Members);
        Assert.All(documents, document => Assert.IsType<SquadDocumentResult.LinkedTeam>(document));
        Assert.NotEmpty(opened);
        Assert.All(opened, path => Assert.True(ConfinedFile.IsInside(path, project), $"Opened outside the project: {path}"));
        Assert.All(documents, document => Assert.DoesNotContain(FixtureWorkspace.Sentinel, document.ToString(), StringComparison.Ordinal));
    }

    /// <summary>
    /// Linked layout with the setting on: the root follows Squad's resolved team root, and the
    /// roster and documents come from the team, still confined to it (SEC-07).
    /// </summary>
    [Fact]
    public async Task WithTheSettingOnTheLinkedFixtureProjectReadsTheTeam()
    {
        var (project, team) = _workspace.LinkedLayout();
        FixtureWorkspace.Write(team, "team decisions", ".squad", "decisions.md");
        using var provider = await _workspace.ProductAsync(FixtureWorkspace.Exited(0, _workspace.HealthOutput("health/linked.json")), follow: true, Ct);

        var resolution = await provider.GetRequiredService<ISquadRootResolver>().ResolveAsync(FixtureWorkspace.ProjectOf(project), Ct);
        var followed = Assert.IsType<SquadRootResolution.Linked>(resolution).Followed;

        Assert.NotNull(followed);
        Assert.Equal(team, followed.AcceptedRoot);
        var roster = await provider.GetRequiredService<ISquadRosterReader>().ReadAsync(followed, Ct);
        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal("ripley,kane,scribe,ralph,rai,fact-checker", string.Join(',', roster.Members.Select(member => member.Id)));
        var teamFile = Assert.IsType<SquadDocumentResult.Found>(await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(followed, SquadDocumentRequest.For(SquadDocumentKind.Team), Ct));
        Assert.Equal(SquadFixtureSet.Text("linked/team/.squad/team.md"), teamFile.Content);
        var decisions = Assert.IsType<SquadDocumentResult.Found>(await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(followed, SquadDocumentRequest.For(SquadDocumentKind.Decisions), Ct));
        Assert.Equal("team decisions", decisions.Content);
    }

    /// <summary>Before the team is cast, the linked project's health already resolves to the team (fixtures.json: exit 1).</summary>
    [Fact]
    public async Task BeforeTheTeamIsCastHealthStillResolvesToTheTeam()
    {
        var (project, team) = _workspace.LinkedLayout();
        using var provider = await _workspace.ProductAsync(FixtureWorkspace.Exited(1, _workspace.HealthOutput("linked/health-before-cast.json")), follow: false, Ct);

        var result = await provider.GetRequiredService<ISquadHealthRunner>().RunAsync(project, Ct);

        Assert.True(result.Available);
        Assert.False(result.OverallPass);
        Assert.Equal(team, result.Metadata?.ResolvedTeamRoot);
    }
}

namespace Workbench.Tests.SquadFixtures;

/// <summary>
/// Every Squad 2.0 fixture through every parser (WB-060). Each row pairs one fixture with what each
/// parser must make of it: the parser the fixture belongs to gives the expected result, and every
/// other parser rejects it cleanly instead of misreading it. When Squad changes a file's shape, the
/// row for that file fails here rather than in the Squad tab.
/// </summary>
/// <remarks>
/// The columns are <see cref="SquadFixtureSet.Health"/>, <see cref="SquadFixtureSet.Config"/>,
/// <see cref="SquadFixtureSet.Capabilities"/> and <see cref="SquadFixtureSet.TeamMd"/>. Expected
/// values come from the README's tables. Never edit a row only to make the suite pass: a changed
/// row is a finding (REFRESHING.md, step 3).
/// </remarks>
public sealed class SquadFixtureParserMatrixTests
{
    private const string NotJson = "rejected: The health report is not valid JSON.";
    private const string NotHealthSchema = "rejected: The health report does not use the squad-health/v1 schema.";
    private const string NoConfigKeys = "Read | warnings=0";
    private const string NotConfigJson = "Unreadable | warnings=1";
    private const string NoBlock = "Missing |  | warnings=0";
    private const string NoRosterTable = "NoRoster |  | warnings=0";

    private const string CastRoster = "Ripley/Lead / Architect/ripley; Parker/Backend Developer/parker; Kane/Test Engineer/kane; ";
    private const string LinkedRoster = "Ripley/Lead / Architect/ripley; Kane/Test Engineer/kane; ";
    private const string BuiltIns = "Scribe/Decision Merger/scribe; Ralph/Work Monitor/ralph; Rai/RAI Reviewer/rai; Fact Checker/Devil's Advocate & Verification Agent/fact-checker";

    /// <summary>One row per <c>fixtures.json</c> entry: path, then health, config, capabilities and team.md results.</summary>
    internal static readonly (string Path, string Health, string Config, string Capabilities, string TeamMd)[] Rows =
    [
        // Health reports (squad health --json). Overall, the five checks in Squad's order, metadata.
        ("health/pass.json", "pass | Pass Pass Pass Skip Skip | backend=local | teamRoot=/workspace/copilot/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/info.json", "pass | Info Pass Pass Skip Skip | backend=local | teamRoot=/workspace/copilot/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/warn.json", "pass | Pass Pass Warn Skip Skip | backend=local | teamRoot=/workspace/copilot/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/fail.json", "fail | Fail Fail Fail Skip Skip | backend=local | teamRoot=/workspace/copilot/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/no-squad.json", "fail | Fail Fail Fail Skip Skip | backend=local | teamRoot=/workspace/plain/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/state-local.json", "fail | Fail Fail Fail Pass Skip | backend=local | teamRoot=/workspace/plain/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/state-orphan.json", "fail | Fail Fail Fail Pass Skip | backend=orphan | teamRoot=/workspace/orphan/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("health/state-two-layer.json", "fail | Fail Fail Fail Pass Skip | backend=two-layer | teamRoot=/workspace/two-layer/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),

        // Health says local although config.json says external-stub (README, "What the captures showed").
        ("health/state-external-stub.json", "pass | Pass Pass Pass Pass Skip | backend=local | teamRoot=/workspace/plain/project | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),

        // A linked project resolves to the team repository.
        ("health/linked.json", "pass | Pass Pass Pass Skip Skip | backend=local | teamRoot=/workspace/linked/team | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),
        ("linked/health-before-cast.json", "fail | Fail Fail Fail Skip Skip | backend=local | teamRoot=/workspace/linked/team | cli=2.0.0", NoConfigKeys, NoBlock, NoRosterTable),

        // Configuration (.squad/config.json).
        ("config/default-copilot.json", NotHealthSchema, "Read | clients=[copilot] | warnings=0", NoBlock, NoRosterTable),
        ("config/state-local.json", NotHealthSchema, "Read | clients=[copilot] | backend=Local | warnings=0", NoBlock, NoRosterTable),
        ("config/state-orphan.json", NotHealthSchema, "Read | clients=[copilot] | backend=Orphan | warnings=0", NoBlock, NoRosterTable),
        ("config/state-two-layer.json", NotHealthSchema, "Read | clients=[copilot] | backend=TwoLayer | warnings=0", NoBlock, NoRosterTable),
        ("config/state-external-stub.json", NotHealthSchema, "Read | clients=[copilot] | backend=ExternalStub | warnings=0", NoBlock, NoRosterTable),
        ("config/clients.json", NotHealthSchema, "Read | clients=[copilot,claude] | warnings=0", NoBlock, NoRosterTable),
        ("config/models.json", NotHealthSchema, "Read | defaultModel=claude-sonnet-5.5 | overrides=kane:claude-opus-5.5 | clients=[copilot,claude] | warnings=0", NoBlock, NoRosterTable),
        ("config/model-profile.json", NotHealthSchema, "Read | defaultModel=claude-sonnet-5.5 | overrides=kane:claude-opus-5.5 | profile=Balanced | clients=[copilot,claude] | warnings=0", NoBlock, NoRosterTable),
        ("config/economy-legacy.json", NotHealthSchema, "Read | economy=True | clients=[copilot] | warnings=0", NoBlock, NoRosterTable),
        ("config/cost-policy-flat.json", NotHealthSchema, "Read | maxCategory=Versatile | clients=[copilot,claude] | warnings=0", NoBlock, NoRosterTable),
        ("config/cost-policy-nested.json", NotHealthSchema, "Read | maxCategory=Lightweight | clients=[copilot,claude] | warnings=0", NoBlock, NoRosterTable),
        ("config/linked-project.json", NotHealthSchema, "Read | clients=[copilot] | teamRoot=../team | warnings=0", NoBlock, NoRosterTable),
        ("linked/project/.squad/config.json", NotHealthSchema, "Read | clients=[copilot] | teamRoot=../team | warnings=0", NoBlock, NoRosterTable),
        ("linked/team/.squad/config.json", NotHealthSchema, "Read | clients=[copilot] | warnings=0", NoBlock, NoRosterTable),

        // Capabilities blocks (.github/agents/squad.agent.md). Name/role/authority/[hints]/id.
        ("capabilities/complete.squad.agent.md", NotJson, NotConfigJson,
            "Complete | Ripley/Lead / Architect/advisory/[Lead / Architect]/ripley; Parker/Backend Developer/advisory/[Backend Developer]/parker; Kane/Test Engineer/edit/[Test Engineer]/kane | warnings=0",
            NoRosterTable),
        ("capabilities/pending.squad.agent.md", NotJson, NotConfigJson, "Pending |  | warnings=0", NoRosterTable),

        // The linked project's own block stays at specialists=0 after the team is cast: complete, and empty.
        ("linked/project/.github/agents/squad.agent.md", NotJson, NotConfigJson, "Complete |  | warnings=0", NoRosterTable),

        // Rosters (team.md) and routing. Name/role/id.
        ("roster/team.md", NotJson, NotConfigJson, NoBlock, "Roster | " + CastRoster + BuiltIns + " | warnings=0"),
        ("roster/team-empty.md", NotJson, NotConfigJson, NoBlock, "Roster |  | warnings=0"),
        ("linked/team/.squad/team.md", NotJson, NotConfigJson, NoBlock, "Roster | " + LinkedRoster + BuiltIns + " | warnings=0"),
        ("roster/routing.md", NotJson, NotConfigJson, NoBlock, NoRosterTable),

        // The linked layout listing: no parser reads it; SquadFixtureLayoutTests checks it.
        ("linked/tree.txt", NotJson, NotConfigJson, NoBlock, NoRosterTable),
    ];

    public static TheoryData<string> Paths => [.. Rows.Select(row => row.Path)];

    /// <summary>AC 1: every fixture from WB-014 has a row, so a new fixture cannot go untested.</summary>
    [Fact]
    public void EveryManifestFixtureHasARow()
    {
        Assert.Equal(
            SquadFixtureSet.Manifest.Select(entry => entry.Path).Order(StringComparer.Ordinal),
            Rows.Select(row => row.Path).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Paths))]
    public void TheHealthParserGivesTheExpectedResult(string path) =>
        Assert.Equal(Row(path).Health, SquadFixtureSet.Health(SquadFixtureSet.Bytes(path)));

    [Theory]
    [MemberData(nameof(Paths))]
    public void TheConfigParserGivesTheExpectedResult(string path) =>
        Assert.Equal(Row(path).Config, SquadFixtureSet.Config(SquadFixtureSet.Bytes(path)));

    [Theory]
    [MemberData(nameof(Paths))]
    public void TheCapabilitiesParserGivesTheExpectedResult(string path) =>
        Assert.Equal(Row(path).Capabilities, SquadFixtureSet.Capabilities(SquadFixtureSet.Bytes(path)));

    [Theory]
    [MemberData(nameof(Paths))]
    public void TheTeamMdParserGivesTheExpectedResult(string path) =>
        Assert.Equal(Row(path).TeamMd, SquadFixtureSet.TeamMd(SquadFixtureSet.Bytes(path)));

    /// <summary>
    /// The same results with Windows line endings and a UTF-8 byte order mark, as a file edited on
    /// Windows would have them. JSON fixtures parse the same; the Markdown parsers accept both.
    /// </summary>
    [Theory]
    [MemberData(nameof(Paths))]
    public void CrlfAndAByteOrderMarkGiveTheSameResults(string path)
    {
        var text = SquadFixtureSet.Text(path).ReplaceLineEndings("\r\n");
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(text)];
        var row = Row(path);

        Assert.Equal(row.Health, SquadFixtureSet.Health(bytes));
        Assert.Equal(row.Config, SquadFixtureSet.Config(bytes));
        Assert.Equal(row.Capabilities, SquadFixtureSet.Capabilities(bytes));
        Assert.Equal(row.TeamMd, SquadFixtureSet.TeamMd(bytes));
    }

    private static (string Path, string Health, string Config, string Capabilities, string TeamMd) Row(string path) =>
        Rows.Single(row => row.Path == path);
}

using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// The roster comes from Squad's Team Capabilities block when it is complete and from
/// <c>team.md</c> otherwise, with SEC-11 member ids, plain-text display names and SEC-07
/// confinement of both files (WB-052, FR-13).
/// </summary>
public sealed class SquadRosterReaderTests : IDisposable
{
    private static readonly string Fixtures = RepositoryLayout.PathOf("tests", "fixtures", "squad");

    /// <summary>
    /// The section Squad 2.0.0 inserts for <c>squad copilot</c>, verbatim from its
    /// <c>insertCopilotSection</c> (dist/cli/core/team-md.js), up to the table.
    /// </summary>
    private const string CopilotSection = """

        ## Coding Agent

        <!-- copilot-auto-assign: false -->

        | Name | Role | Charter | Status |
        |------|------|---------|--------|
        | @copilot | Coding Agent | — | 🤖 Coding Agent |

        """;

    private readonly SquadTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Complete => Fixture("capabilities", "complete.squad.agent.md");

    private static string Pending => Fixture("capabilities", "pending.squad.agent.md");

    private static string TeamMd => Fixture("roster", "team.md");

    public void Dispose() => _tree.Dispose();

    /// <summary>AC: the complete block fixture gives the roster, with roles, authority and routing hints, labelled as the block.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task TheCompleteBlockFixtureIsTheRoster(string lineEnding)
    {
        WriteAgentFile(Complete.ReplaceLineEndings(lineEnding));
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await Read();

        Assert.Equal(RosterSource.CapabilitiesBlock, roster.Source);
        Assert.Empty(roster.Warnings);
        Assert.Collection(
            roster.Members,
            m => AssertMember(m, "Ripley", "Lead / Architect", "advisory", ["Lead / Architect"], "ripley"),
            m => AssertMember(m, "Parker", "Backend Developer", "advisory", ["Backend Developer"], "parker"),
            m => AssertMember(m, "Kane", "Test Engineer", "edit", ["Test Engineer"], "kane"));
    }

    /// <summary>AC: the pending block fixture is treated as absent, so the roster comes from <c>team.md</c> without a warning.</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task ThePendingBlockFixtureFallsBackToTeamMd(string lineEnding)
    {
        WriteAgentFile(Pending.ReplaceLineEndings(lineEnding));
        _tree.WriteSquadFile("team.md", TeamMd.ReplaceLineEndings(lineEnding));

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
        AssertTeamMdFixtureRoster(roster);
        Assert.Equal(SquadRosterReader.BlockState.Pending, SquadRosterReader.ParseCapabilities(Pending).State);
    }

    /// <summary>
    /// The linked project's own block says <c>specialists=0</c>. It is still a complete block, so
    /// it is the roster (empty), as spec 2.14 says for a linked team.
    /// </summary>
    [Fact]
    public async Task ACompleteBlockWithNoSpecialistsIsAnEmptyRoster()
    {
        WriteAgentFile(Fixture("linked", "project", ".github", "agents", "squad.agent.md"));

        var roster = await Read();

        Assert.Equal(RosterSource.CapabilitiesBlock, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Empty(roster.Warnings);
    }

    /// <summary>
    /// AC: malformed blocks. Each is the real complete fixture with one change, so the rest of the
    /// file is Squad's own; each is treated as absent with a warning, and <c>team.md</c> is used.
    /// </summary>
    [Theory]
    [InlineData("no end marker")]
    [InlineData("two blocks")]
    [InlineData("no capabilities comment")]
    [InlineData("unclosed capabilities comment")]
    [InlineData("schema 2")]
    [InlineData("unknown status")]
    [InlineData("specialist count too high")]
    [InlineData("specialist count not a number")]
    [InlineData("no specialist count")]
    [InlineData("hint count too low")]
    [InlineData("repeated attribute")]
    [InlineData("row with an extra cell")]
    [InlineData("row with an empty agent")]
    [InlineData("no agent column")]
    [InlineData("no delimiter row")]
    [InlineData("no specialists section")]
    [InlineData("no routing hints section")]
    public async Task AMalformedBlockFallsBackToTeamMdWithAWarning(string change)
    {
        var text = Malformed(Complete, change);
        Assert.NotEqual(Complete, text);
        WriteAgentFile(text);
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await Read();

        Assert.Equal(SquadRosterReader.BlockState.Malformed, SquadRosterReader.ParseCapabilities(text).State);
        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
        AssertTeamMdFixtureRoster(roster);
    }

    /// <summary>
    /// A routing-hint row with fewer cells than its header is malformed. The reader must not index
    /// past the row (an <see cref="IndexOutOfRangeException"/> would break the never-throws
    /// contract of <see cref="ISquadRosterReader"/>); it falls back to <c>team.md</c> with one warning.
    /// </summary>
    [Fact]
    public async Task AHintRowWithAMissingCellFallsBackToTeamMdWithoutThrowing()
    {
        await AssertMalformedFallsBackWithoutThrowing(Malformed(Complete, "hint row with a missing cell"));
    }

    /// <summary>
    /// A routing-hint table without a <c>Domain</c> or <c>Route to</c> column is malformed. The reader
    /// must not index column -1; it falls back to <c>team.md</c> with one warning.
    /// </summary>
    [Theory]
    [InlineData("no domain column")]
    [InlineData("no route to column")]
    public async Task AHintTableWithoutDomainOrRouteToFallsBackToTeamMdWithoutThrowing(string change)
    {
        await AssertMalformedFallsBackWithoutThrowing(Malformed(Complete, change));
    }

    /// <summary>
    /// An unclosed capabilities comment is malformed even when its last attribute is exactly three
    /// characters (<c>x=1</c>): cutting the missing <c>--&gt;</c> off it would leave every other
    /// attribute intact, so only the closing-marker check rejects it.
    /// </summary>
    [Fact]
    public async Task AnUnclosedCapabilitiesCommentEndingInAnAttributeFallsBackToTeamMd()
    {
        await AssertMalformedFallsBackWithoutThrowing(Malformed(Complete, "unclosed capabilities comment ending in an attribute"));
    }

    /// <summary>
    /// A <c>team.md</c> member table with no <c>Role</c> column is not a roster table. With only the
    /// Members table changed, the other sections are still read; with every table changed, there is
    /// no roster and one warning.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATeamMdTableWithoutARoleColumnIsNotARoster(bool membersOnly)
    {
        var text = WithoutRoleColumn(TeamMd, membersOnly);
        Assert.NotEqual(TeamMd, text);
        _tree.WriteSquadFile("team.md", text);

        var roster = await Read();

        if (membersOnly)
        {
            Assert.Equal(RosterSource.TeamMd, roster.Source);
            Assert.Empty(roster.Warnings);
            Assert.Equal(["Scribe", "Ralph", "Rai", "Fact Checker"], roster.Members.Select(m => m.DisplayName));
            Assert.All(roster.Members, m => Assert.NotNull(m.Role));
        }
        else
        {
            Assert.Equal(RosterSource.None, roster.Source);
            Assert.Empty(roster.Members);
            Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
        }
    }

    /// <summary>
    /// T-A8: a cap-sized <c>team.md</c> of unspaced <c>##Members</c> headings followed by one table.
    /// Each heading ends the section before it, so the table is read once (200 members), not once
    /// per heading.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task UnspacedHeadingsEndTheSectionBeforeThemSoATableIsReadOnce()
    {
        var text = new StringBuilder();
        while (text.Length < SquadRosterReader.MaxTeamFileBytes - 8_000)
        {
            text.Append("##Members\n");
        }

        text.Append(RosterTable(200));
        Assert.True(Encoding.UTF8.GetByteCount(text.ToString()) <= SquadRosterReader.MaxTeamFileBytes);
        _tree.WriteSquadFile("team.md", text.ToString());

        var roster = await ReadWithinTimeBound();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
        Assert.Equal(200, roster.Members.Count);
    }

    /// <summary>
    /// T-A8: only the first table of a section is read. A cap-sized second table under the same
    /// heading is not read against the first table's header, so the roster is unchanged.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task OnlyTheFirstTableOfATeamMdSectionIsRead()
    {
        var second = new StringBuilder("\nAlso:\n\n");
        second.Append(RosterTable(SquadRosterReader.MaxTeamFileBytes / 24));
        var text = TeamMd.Replace("\n## Built-in Support Agents", second + "\n## Built-in Support Agents", StringComparison.Ordinal);
        Assert.NotEqual(TeamMd, text);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= SquadRosterReader.MaxTeamFileBytes);
        _tree.WriteSquadFile("team.md", text);

        var roster = await ReadWithinTimeBound();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
        AssertTeamMdFixtureRoster(roster);
    }

    /// <summary>T-A8: a cap-sized <c>team.md</c> with more than <see cref="SquadRosterReader.MaxMembers"/> members is no roster, with one warning.</summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ATeamMdWithMoreMembersThanTheCapIsNoRoster()
    {
        var text = "# Squad Team\n\n## Members\n\n" + RosterTable(SquadRosterReader.MaxTeamFileBytes / 24);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= SquadRosterReader.MaxTeamFileBytes);
        _tree.WriteSquadFile("team.md", text);

        var roster = await ReadWithinTimeBound();

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
    }

    [Fact]
    public async Task ATeamMdAtTheMemberCapIsTheRoster()
    {
        _tree.WriteSquadFile("team.md", "# Squad Team\n\n## Members\n\n" + RosterTable(SquadRosterReader.MaxMembers));

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadRosterReader.MaxMembers, roster.Members.Count);
        Assert.Empty(roster.Warnings);
    }

    /// <summary>T-A8: a cap-sized block with more than <see cref="SquadRosterReader.MaxMembers"/> specialists is malformed; <c>team.md</c> is used.</summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ABlockWithMoreSpecialistsThanTheCapFallsBackToTeamMd()
    {
        var count = 0;
        var specialists = new StringBuilder();
        var room = SquadRosterReader.MaxAgentFileBytes - Complete.Length - 4_000;
        while (specialists.Length < room)
        {
            specialists.Append(CultureInfo.InvariantCulture, $"| s{++count} | Role | edit | Focus |\n");
        }

        await AssertBlockFallsBackWithinTimeBound(Block(specialists.ToString(), count, string.Empty, 0));
    }

    /// <summary>T-A8: a cap-sized block with more than <see cref="SquadRosterReader.MaxHints"/> routing hints is malformed; <c>team.md</c> is used.</summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ABlockWithMoreHintsThanTheCapFallsBackToTeamMd()
    {
        var count = 0;
        var hints = new StringBuilder();
        var room = SquadRosterReader.MaxAgentFileBytes - Complete.Length - 4_000;
        while (hints.Length < room)
        {
            hints.Append(CultureInfo.InvariantCulture, $"| d{++count} | x{count} |\n");
        }

        await AssertBlockFallsBackWithinTimeBound(Block(Specialists(3), 3, hints.ToString(), count));
    }

    /// <summary>
    /// T-A8: the specialists-times-hints shape at the caps: every hint routes to every specialist.
    /// Each member would get more than <see cref="SquadRosterReader.MaxHintsPerMember"/> hints, so
    /// the block is malformed and <c>team.md</c> is used.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ABlockGivingAMemberMoreHintsThanTheCapFallsBackToTeamMd()
    {
        var everyone = string.Join(", ", Enumerable.Range(1, SquadRosterReader.MaxMembers).Select(i => $"s{i}"));
        var hints = string.Concat(Enumerable.Range(1, SquadRosterReader.MaxHints).Select(i => $"| d{i} | {everyone} |\n"));
        var text = Block(Specialists(SquadRosterReader.MaxMembers), SquadRosterReader.MaxMembers, hints, SquadRosterReader.MaxHints);
        Assert.True(Encoding.UTF8.GetByteCount(text) <= SquadRosterReader.MaxAgentFileBytes);

        await AssertBlockFallsBackWithinTimeBound(text);
    }

    [Fact]
    public void ABlockAtEveryCapIsComplete()
    {
        var hints = string.Concat(Enumerable.Range(1, SquadRosterReader.MaxHints).Select(i => $"| d{i} | s{(i % 4) + 1} |\n"));
        var text = Block(Specialists(SquadRosterReader.MaxMembers), SquadRosterReader.MaxMembers, hints, SquadRosterReader.MaxHints);

        var (state, members, _) = SquadRosterReader.ParseCapabilities(text);

        Assert.Equal(SquadRosterReader.BlockState.Complete, state);
        Assert.Equal(SquadRosterReader.MaxMembers, members.Count);
        Assert.Equal(SquadRosterReader.MaxHintsPerMember, members[0].RoutingHints.Count);
    }

    /// <summary>
    /// Kane's advisory: one row over each cap is enough to refuse it, so a cap loosened by one is
    /// caught. The over-cap tests above use inputs far over the cap and would miss that.
    /// </summary>
    [Theory]
    [InlineData("specialists")]
    [InlineData("hints")]
    [InlineData("hints per member")]
    [Trait("Security", "SEC-09")]
    public async Task ABlockOneOverACapFallsBackToTeamMd(string cap)
    {
        var over = cap switch
        {
            "specialists" => Block(Specialists(SquadRosterReader.MaxMembers + 1), SquadRosterReader.MaxMembers + 1, string.Empty, 0),
            "hints" => Block(Specialists(8), 8, HintRows(SquadRosterReader.MaxHints + 1, i => $"s{(i % 8) + 1}"), SquadRosterReader.MaxHints + 1),
            "hints per member" => Block(Specialists(1), 1, HintRows(SquadRosterReader.MaxHintsPerMember + 1, _ => "s1"), SquadRosterReader.MaxHintsPerMember + 1),
            _ => throw new ArgumentOutOfRangeException(nameof(cap), cap, "Unknown cap."),
        };

        await AssertBlockFallsBackWithinTimeBound(over);
    }

    [Fact]
    [Trait("Security", "SEC-09")]
    public async Task ATeamMdOneOverTheMemberCapIsNoRoster()
    {
        _tree.WriteSquadFile("team.md", "# Squad Team\n\n## Members\n\n" + RosterTable(SquadRosterReader.MaxMembers + 1));

        var roster = await ReadWithinTimeBound();

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>
    /// A block with no rows and no valid <c>specialists=</c> count is malformed. Only the count
    /// check can catch it: with no rows, the row-count check would see 0 = 0. Were it read as
    /// complete, it would be an empty roster, which does not fall back, so <c>team.md</c> would be
    /// hidden with no warning.
    /// </summary>
    [Theory]
    [InlineData("<!-- squad:capabilities schema=1 taskTypes=0 hints=0 -->")]
    [InlineData("<!-- squad:capabilities schema=1 specialists=zero taskTypes=0 hints=0 -->")]
    public async Task AnEmptyBlockWithoutANumericSpecialistCountFallsBackToTeamMd(string header) =>
        await AssertBlockFallsBackWithinTimeBound(EmptyBlock(header));

    /// <summary>
    /// A block with no rows and no valid <c>hints=</c> count is malformed, for the same reason as
    /// <see cref="AnEmptyBlockWithoutANumericSpecialistCountFallsBackToTeamMd"/>.
    /// </summary>
    [Theory]
    [InlineData("<!-- squad:capabilities schema=1 specialists=0 taskTypes=0 -->")]
    [InlineData("<!-- squad:capabilities schema=1 specialists=0 taskTypes=0 hints=none -->")]
    public async Task AnEmptyBlockWithoutANumericHintCountFallsBackToTeamMd(string header) =>
        await AssertBlockFallsBackWithinTimeBound(EmptyBlock(header));

    /// <summary>A file with no block at all (a hand-written agent file) falls back without a warning.</summary>
    [Fact]
    public async Task AnAgentFileWithNoBlockFallsBackWithoutAWarning()
    {
        var text = Complete.Replace(SquadRosterReader.BeginMarker, string.Empty, StringComparison.Ordinal);
        WriteAgentFile(text);
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await Read();

        Assert.Equal(SquadRosterReader.BlockState.Missing, SquadRosterReader.ParseCapabilities(text).State);
        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
    }

    /// <summary>Projects set up only for other hosts have no agent file (spec 2.14): <c>team.md</c> is used, no warning.</summary>
    [Fact]
    public async Task NoAgentFileFallsBackToTeamMd()
    {
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
        AssertTeamMdFixtureRoster(roster);
    }

    [Fact]
    public async Task TheEmptyTeamMdFixtureIsAnEmptyRoster()
    {
        _tree.WriteSquadFile("team.md", Fixture("roster", "team-empty.md"));

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Empty(roster.Warnings);
    }

    [Fact]
    public async Task NoFilesIsNoRosterWithoutAWarning()
    {
        _tree.SquadDirectory();

        var roster = await Read();

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Empty(roster.Warnings);
    }

    [Fact]
    public async Task ATeamMdWithNoRosterTableIsNoRosterWithAWarning()
    {
        _tree.WriteSquadFile("team.md", "# Squad Team\n\n## Members\n\nNobody yet.\n");

        var roster = await Read();

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>AC: a <c>team.md</c> with reordered or extra columns still parses, by header name.</summary>
    [Fact]
    public async Task ATeamMdWithReorderedAndExtraColumnsStillParses()
    {
        var reordered = string.Join('\n', TeamMd.Split('\n').Select(Reorder));
        Assert.Contains("| Status | Notes | Charter | Role | Name |", reordered, StringComparison.Ordinal);
        _tree.WriteSquadFile("team.md", reordered);

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Empty(roster.Warnings);
        AssertTeamMdFixtureRoster(roster);
    }

    /// <summary>AC: the roster source is exposed for the UI on the public contract.</summary>
    [Fact]
    public void TheRosterSourceIsPartOfThePublicContract()
    {
        Assert.True(typeof(SquadRoster).IsPublic);
        Assert.True(typeof(SquadMember).IsPublic);
        Assert.True(typeof(RosterSource).IsPublic);
        Assert.True(typeof(ISquadRosterReader).IsPublic);
        Assert.Equal(typeof(RosterSource), typeof(SquadRoster).GetProperty(nameof(SquadRoster.Source))!.PropertyType);
        Assert.False(typeof(SquadRosterReader).IsPublic);
        Assert.False(typeof(SquadPaths).IsPublic);

        var services = new ServiceCollection();
        services.AddWorkbenchCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<SquadRosterReader>(provider.GetRequiredService<ISquadRosterReader>());
    }

    /// <summary>The #53 acceptance test builds a roster directly with a traversal id, so the record has a public constructor.</summary>
    [Fact]
    public void ARosterCanBeBuiltDirectly()
    {
        var roster = new SquadRoster(RosterSource.TeamMd, [new SquadMember("x", null, null, [], "../../.ssh")], []);

        Assert.Equal("../../.ssh", Assert.Single(roster.Members).Id);
    }

    /// <summary>Ids that fail SEC-11 and can be written in one table cell, plus the traversal ids of design review risk 8.</summary>
    public static TheoryData<string> InvalidIds =>
    [
        .. InvalidNames.Names.Where(name => name.Trim().Length > 0 && name.IndexOfAny(['\n', '\r', '|', '`']) < 0),
        "../../.ssh",
        "..",
        "a\\..\\..\\b",
    ];

    /// <summary>
    /// AC (SEC-11): a <c>team.md</c> charter path naming an id that fails SEC-11, including
    /// <c>../../.ssh</c>, leaves that member listed without an id, with a warning that does not
    /// repeat the id; no other member is affected.
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidIds))]
    [Trait("Security", "SEC-11")]
    public async Task ATeamMdMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning(string id)
    {
        _tree.WriteSquadFile("team.md", TeamMd.Replace(".squad/agents/parker/charter.md", $".squad/agents/{id}/charter.md", StringComparison.Ordinal));

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        var warning = Assert.Single(roster.Warnings);
        Assert.Equal(SquadWarningKind.InvalidName, warning.Kind);
        AssertNoEcho(id, warning);
        Assert.Equal(7, roster.Members.Count);
        var parker = roster.Members[1];
        Assert.Equal("Parker", parker.DisplayName);
        Assert.Null(parker.Id);
        Assert.Equal(["ripley", "kane", "scribe", "ralph", "rai", "fact-checker"], roster.Members.Where(m => m != parker).Select(m => m.Id));
    }

    /// <summary>AC (SEC-11): the same for a block member, whose id comes from its name.</summary>
    [Theory]
    [MemberData(nameof(InvalidIds))]
    [Trait("Security", "SEC-11")]
    public async Task ABlockMemberWithAnInvalidIdIsExcludedFromDocumentsWithAWarning(string name)
    {
        WriteAgentFile(Complete.Replace("| Parker |", $"| {Escape(name)} |", StringComparison.Ordinal));

        var roster = await Read();

        Assert.Equal(RosterSource.CapabilitiesBlock, roster.Source);
        var warning = Assert.Single(roster.Warnings);
        Assert.Equal(SquadWarningKind.InvalidName, warning.Kind);
        AssertNoEcho(name, warning);
        Assert.Equal(3, roster.Members.Count);
        Assert.Equal(name, roster.Members[1].DisplayName);
        Assert.Null(roster.Members[1].Id);
        Assert.Equal("ripley", roster.Members[0].Id);
        Assert.Equal("kane", roster.Members[2].Id);
    }

    /// <summary>A charter cell that is not Squad's <c>.squad/agents/&lt;id&gt;/charter.md</c> gives no id, so it cannot point elsewhere.</summary>
    [Theory]
    [InlineData("`../../.ssh/charter.md`")]
    [InlineData("`.squad/agents/parker/notes.md`")]
    [InlineData("`/etc/passwd`")]
    [InlineData("[charter](.squad/agents/parker/charter.md)")]
    [InlineData("`kane`")]
    [InlineData("`xxxxxxxxxxxxxxkane/charter.md`")]
    [Trait("Security", "SEC-11")]
    public async Task AnUnexpectedCharterCellGivesNoId(string charter)
    {
        _tree.WriteSquadFile("team.md", TeamMd.Replace("`.squad/agents/parker/charter.md`", charter, StringComparison.Ordinal));

        var roster = await Read();

        Assert.Null(roster.Members[1].Id);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>AC: display names with spaces or <c>@</c> ("Fact Checker", "@copilot") load in full from <c>team.md</c>, as written.</summary>
    [Fact]
    public async Task DisplayNamesWithSpacesAndAtSignsLoadInFullFromTeamMd()
    {
        _tree.WriteSquadFile("team.md", TeamMd.Replace("## Project Context", CopilotSection + "## Project Context", StringComparison.Ordinal));

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(
            ["Ripley", "Parker", "Kane", "Scribe", "Ralph", "Rai", "Fact Checker", "@copilot"],
            roster.Members.Select(m => m.DisplayName));
        var factChecker = roster.Members[6];
        Assert.Equal("Devil's Advocate & Verification Agent", factChecker.Role);
        Assert.Equal("fact-checker", factChecker.Id);
        var copilot = roster.Members[7];
        Assert.Equal("Coding Agent", copilot.Role);

        // "@copilot" has no agents/ folder and fails SEC-11, so it has no documents, and says so.
        Assert.Null(copilot.Id);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>AC: the same names load in full from the block, with their routing hints.</summary>
    [Fact]
    public async Task DisplayNamesWithSpacesAndAtSignsLoadInFullFromTheBlock()
    {
        WriteAgentFile(Complete
            .Replace("Ripley", "Fact Checker", StringComparison.Ordinal)
            .Replace("Parker", "@copilot", StringComparison.Ordinal));

        var roster = await Read();

        Assert.Equal(RosterSource.CapabilitiesBlock, roster.Source);
        Assert.Collection(
            roster.Members,
            m => AssertMember(m, "Fact Checker", "Lead / Architect", "advisory", ["Lead / Architect"], "fact-checker"),
            m => AssertMember(m, "@copilot", "Backend Developer", "advisory", ["Backend Developer"], null),
            m => AssertMember(m, "Kane", "Test Engineer", "edit", ["Test Engineer"], "kane"));
    }

    /// <summary>Squad escapes <c>|</c> and <c>\</c> in block cells; the name is shown as written, not as escaped.</summary>
    [Fact]
    public void BlockEscapesAreUndone()
    {
        var text = Complete.Replace("| Parker |", "| Par\\|ker\\\\ |", StringComparison.Ordinal);

        var (state, members, _) = SquadRosterReader.ParseCapabilities(text);

        Assert.Equal(SquadRosterReader.BlockState.Complete, state);
        Assert.Equal("Par|ker\\", members[1].DisplayName);
        Assert.Null(members[1].Id);
    }

    [Theory]
    [InlineData("Ripley", "ripley")]
    [InlineData("Fact Checker", "fact-checker")]
    [InlineData("fact-checker", "fact-checker")]
    [InlineData("Scribe", "scribe")]
    [InlineData("RAI", "rai")]
    [InlineData("Steve Rogers", "steve rogers")]
    [InlineData("\u212Aane", "\u212Aane")]
    [InlineData("Fact Che\u212Aer", "fact che\u212Aer")]
    public void MemberIdsAreDerivedAsSquadDoesWithoutNonAsciiFolding(string name, string expected)
    {
        Assert.Equal(expected, SquadRosterReader.MemberId(name));
    }

    /// <summary>AC (SEC-07): a capabilities file linked outside the root is refused; <c>team.md</c> is used and labelled; the sentinel never appears.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AnAgentFileLinkedOutsideTheRootIsRefusedAndTeamMdIsUsed()
    {
        WriteOutsideSentinels();
        Directory.CreateDirectory(AgentsFolder);
        File.CreateSymbolicLink(AgentFilePath, Path.Combine(_tree.Outside, "squad.agent.md"));
        _tree.WriteSquadFile("team.md", TeamMd);

        await AssertAgentFileRefusedAndTeamMdUsed();
    }

    /// <summary>AC (SEC-07): <c>.github</c> linked to a folder outside the root is refused in the same way.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AGithubFolderLinkedOutsideTheRootIsRefusedAndTeamMdIsUsed()
    {
        WriteOutsideSentinels();
        Directory.CreateSymbolicLink(Path.Combine(_tree.Project, ".github"), _tree.Outside);
        _tree.WriteSquadFile("team.md", TeamMd);

        await AssertAgentFileRefusedAndTeamMdUsed();
    }

    /// <summary>AC (SEC-07): <c>.github/agents</c> linked to a folder outside the root is refused in the same way.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AnAgentsFolderLinkedOutsideTheRootIsRefusedAndTeamMdIsUsed()
    {
        WriteOutsideSentinels();
        Directory.CreateDirectory(Path.Combine(_tree.Project, ".github"));
        Directory.CreateSymbolicLink(AgentsFolder, _tree.Outside);
        _tree.WriteSquadFile("team.md", TeamMd);

        await AssertAgentFileRefusedAndTeamMdUsed();
    }

    /// <summary>AC (SEC-07): <c>team.md</c> linked outside the root is refused; with no capabilities file there is no roster, and a warning.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ATeamMdLinkedOutsideTheRootIsRefused()
    {
        WriteOutsideSentinels();
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "team.md"), Path.Combine(_tree.Outside, "team.md"));

        AssertNoRoster(await Read(), refusals: 1);
    }

    /// <summary>AC (SEC-07): <c>.squad</c> linked to a folder outside the root is refused in the same way.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderLinkedOutsideTheRootIsRefused()
    {
        WriteOutsideSentinels();
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        AssertNoRoster(await Read(), refusals: 1);
    }

    /// <summary>AC: both files refused gives no roster and a warning for each.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task BothFilesRefusedIsNoRosterWithWarnings()
    {
        WriteOutsideSentinels();
        Directory.CreateSymbolicLink(Path.Combine(_tree.Project, ".github"), _tree.Outside);
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        AssertNoRoster(await Read(), refusals: 2);
    }

    /// <summary>AC (SEC-07, Windows): <c>.squad</c>, <c>.github</c> and <c>.github/agents</c> as junctions out of the root are each refused.</summary>
    [Theory]
    [InlineData(".squad")]
    [InlineData(".github")]
    [InlineData(".github/agents")]
    [Trait("Security", "SEC-07")]
    public async Task AFolderJunctionOutsideTheRootIsRefusedOnWindows(string folder)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");
        WriteOutsideSentinels();
        if (folder == ".squad")
        {
            SquadTree.CreateJunction(_tree.SquadPath, _tree.Outside);
            AssertNoRoster(await Read(), refusals: 1);
            return;
        }

        _tree.WriteSquadFile("team.md", TeamMd);
        if (folder == ".github")
        {
            SquadTree.CreateJunction(Path.Combine(_tree.Project, ".github"), _tree.Outside);
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(_tree.Project, ".github"));
            SquadTree.CreateJunction(AgentsFolder, _tree.Outside);
        }

        await AssertAgentFileRefusedAndTeamMdUsed();
    }

    /// <summary>A FIFO named <c>squad.agent.md</c> is refused without waiting, and <c>team.md</c> is used.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASpecialAgentFileIsRefusedWithoutHanging()
    {
        Directory.CreateDirectory(AgentsFolder);
        using var special = SquadTree.CreateSpecialFile(AgentFilePath);
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await new SquadRosterReader().ReadAsync(_tree.Root, Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Refused, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>Files that exist but cannot be opened are reported as unreadable; the reader returns rather than throws.</summary>
    [Fact]
    public async Task FilesThatCannotBeOpenedAreUnreadable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows opens the file without native calls, so the seam is never reached.");
        WriteAgentFile(Complete);
        _tree.WriteSquadFile("team.md", TeamMd);

        SquadRoster roster;
        using (RegularFile.UseCalls(new FailingFStat()))
        {
            roster = await Read();
        }

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Equal([SquadWarningKind.Unreadable, SquadWarningKind.Unreadable], roster.Warnings.Select(w => w.Kind));
    }

    /// <summary>A capabilities file over the cap is not parsed (a cut block could drop members), and <c>team.md</c> is used.</summary>
    [Fact]
    public async Task AnAgentFileLargerThanTheCapFallsBackToTeamMd()
    {
        WriteAgentFile(Complete + new string(' ', SquadRosterReader.MaxAgentFileBytes));
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
    }

    [Fact]
    public async Task ATeamMdLargerThanTheCapIsNoRoster()
    {
        _tree.WriteSquadFile("team.md", TeamMd + new string(' ', SquadRosterReader.MaxTeamFileBytes));

        var roster = await Read();

        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
    }

    /// <summary>A root whose project or squad directory is not under its accepted root reads nothing.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task DirectoriesOutsideTheAcceptedRootAreRefused()
    {
        WriteOutsideSentinels();
        var root = new SquadRoot(_tree.Outside, _tree.Project, _tree.Outside, SquadRootSource.ProjectLocal);

        AssertNoRoster(await new SquadRosterReader().ReadAsync(root, Ct), refusals: 2);
    }

    private string AgentsFolder => Path.Combine(_tree.Project, ".github", "agents");

    private string AgentFilePath => Path.Combine(AgentsFolder, "squad.agent.md");

    private static string Fixture(params string[] parts) => File.ReadAllText(Path.Combine([Fixtures, .. parts]));

    private Task<SquadRoster> Read() => new SquadRosterReader().ReadAsync(_tree.Root, Ct);

    private void WriteAgentFile(string content)
    {
        Directory.CreateDirectory(AgentsFolder);
        File.WriteAllText(AgentFilePath, content);
    }

    /// <summary>
    /// Outside the root: a complete block and a roster table naming the sentinel, at every path a
    /// link out of the project could reach (<c>.github</c>, <c>.github/agents</c>, <c>.squad</c>,
    /// and the files themselves). Were any read, the sentinel would be a member.
    /// </summary>
    private void WriteOutsideSentinels()
    {
        var block = Complete.Replace("Ripley", SquadTree.Sentinel, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_tree.Outside, "squad.agent.md"), block);
        Directory.CreateDirectory(Path.Combine(_tree.Outside, "agents"));
        File.WriteAllText(Path.Combine(_tree.Outside, "agents", "squad.agent.md"), block);
        File.WriteAllText(Path.Combine(_tree.Outside, "team.md"), TeamMd.Replace("Ripley", SquadTree.Sentinel, StringComparison.Ordinal).Replace("ripley", SquadTree.Sentinel, StringComparison.Ordinal));
    }

    private async Task AssertAgentFileRefusedAndTeamMdUsed()
    {
        var roster = await Read();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Refused, Assert.Single(roster.Warnings).Kind);
        AssertTeamMdFixtureRoster(roster);
        AssertNoSentinel(roster);
    }

    private static void AssertNoRoster(SquadRoster roster, int refusals)
    {
        Assert.Equal(RosterSource.None, roster.Source);
        Assert.Empty(roster.Members);
        Assert.Equal(Enumerable.Repeat(SquadWarningKind.Refused, refusals), roster.Warnings.Select(w => w.Kind));
        AssertNoSentinel(roster);
    }

    private static void AssertNoSentinel(SquadRoster roster)
    {
        var text = string.Join(
            "\n",
            roster.Members.SelectMany(m => new[] { m.DisplayName, m.Role, m.Authority, m.Id }.Concat(m.RoutingHints))
                .Concat(roster.Warnings.Select(w => w.Message)));
        Assert.DoesNotContain(SquadTree.Sentinel, text, StringComparison.Ordinal);
    }

    private static void AssertTeamMdFixtureRoster(SquadRoster roster)
    {
        Assert.Equal(["Ripley", "Parker", "Kane", "Scribe", "Ralph", "Rai", "Fact Checker"], roster.Members.Select(m => m.DisplayName));
        Assert.Equal(["Lead / Architect", "Backend Developer", "Test Engineer", "Decision Merger", "Work Monitor", "RAI Reviewer", "Devil's Advocate & Verification Agent"], roster.Members.Select(m => m.Role));
        Assert.Equal(["ripley", "parker", "kane", "scribe", "ralph", "rai", "fact-checker"], roster.Members.Select(m => m.Id));
        Assert.All(roster.Members, m => Assert.Null(m.Authority));
        Assert.All(roster.Members, m => Assert.Empty(m.RoutingHints));
    }

    private static void AssertMember(SquadMember member, string name, string role, string authority, string[] hints, string? id)
    {
        Assert.Equal(name, member.DisplayName);
        Assert.Equal(role, member.Role);
        Assert.Equal(authority, member.Authority);
        Assert.Equal(hints, member.RoutingHints);
        Assert.Equal(id, member.Id);
    }

    /// <summary>The rejected id appears nowhere in the warning.</summary>
    private static void AssertNoEcho(string value, SquadWarning warning)
    {
        if (value.Trim().Length >= 2)
        {
            Assert.DoesNotContain(value, warning.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Escapes a cell value as Squad's <c>sanitizeMetadataText</c> does for table syntax.</summary>
    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);

    /// <summary>The read, on the thread pool so a runaway parse cannot block the test, failing after 10 seconds.</summary>
    private Task<SquadRoster> ReadWithinTimeBound() => Task.Run(Read, Ct).WaitAsync(TimeSpan.FromSeconds(10), Ct);

    private async Task AssertBlockFallsBackWithinTimeBound(string text)
    {
        Assert.True(Encoding.UTF8.GetByteCount(text) <= SquadRosterReader.MaxAgentFileBytes);
        Assert.Equal(SquadRosterReader.BlockState.Malformed, SquadRosterReader.ParseCapabilities(text).State);
        WriteAgentFile(text);
        _tree.WriteSquadFile("team.md", TeamMd);

        var roster = await ReadWithinTimeBound();

        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
        AssertTeamMdFixtureRoster(roster);
    }

    /// <summary>A <c>team.md</c> member table with <paramref name="rows"/> members named <c>m1</c>, <c>m2</c>, and so on.</summary>
    private static string RosterTable(int rows) =>
        "| Name | Role | Charter | Status |\n|------|------|---------|--------|\n"
        + string.Concat(Enumerable.Range(1, rows).Select(i => $"| m{i} | R | - | A |\n"));

    /// <summary>Specialist rows named <c>s1</c>, <c>s2</c>, and so on.</summary>
    private static string Specialists(int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"| s{i} | Role | edit | Focus |\n"));

    /// <summary>Routing-hint rows with domains <c>d1</c>, <c>d2</c>, and so on, each routed to <paramref name="target"/>.</summary>
    private static string HintRows(int count, Func<int, string> target) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"| d{i} | {target(i)} |\n"));

    /// <summary>The linked project's block, which has no rows (<c>specialists=0 taskTypes=0 hints=0</c>), with its capabilities comment replaced.</summary>
    private static string EmptyBlock(string header)
    {
        const string Original = "<!-- squad:capabilities schema=1 specialists=0 taskTypes=0 hints=0 -->";
        var text = Fixture("linked", "project", ".github", "agents", "squad.agent.md");
        Assert.Contains(Original, text, StringComparison.Ordinal);
        return text.Replace(Original, header, StringComparison.Ordinal);
    }

    /// <summary>The complete fixture with its specialist and routing-hint rows and counts replaced.</summary>
    private static string Block(string specialistRows, int specialistCount, string hintRows, int hintCount)
    {
        const string Delimiter2 = "| --- | --- |\n";
        const string Delimiter4 = "| --- | --- | --- | --- |\n";
        var text = Complete.Replace(
            "<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=3 -->",
            $"<!-- squad:capabilities schema=1 specialists={specialistCount} taskTypes=3 hints={hintCount} -->",
            StringComparison.Ordinal);
        var specialistsStart = text.IndexOf(Delimiter4, StringComparison.Ordinal) + Delimiter4.Length;
        var specialistsEnd = text.IndexOf("\n### Supported task types", specialistsStart, StringComparison.Ordinal);
        text = text[..specialistsStart] + specialistRows + text[specialistsEnd..];
        var hintsStart = text.IndexOf(Delimiter2, text.IndexOf("### Routing hints", StringComparison.Ordinal), StringComparison.Ordinal) + Delimiter2.Length;
        var hintsEnd = text.IndexOf("\n### Capability boundaries", hintsStart, StringComparison.Ordinal);
        return text[..hintsStart] + hintRows + text[hintsEnd..];
    }

    /// <summary>
    /// Reads a malformed block without letting an exception escape, then checks it was treated as
    /// absent: <c>team.md</c> is the roster, with exactly one <c>Unreadable</c> warning.
    /// </summary>
    private async Task AssertMalformedFallsBackWithoutThrowing(string text)
    {
        Assert.NotEqual(Complete, text);
        WriteAgentFile(text);
        _tree.WriteSquadFile("team.md", TeamMd);

        SquadRoster? roster = null;
        var thrown = await Record.ExceptionAsync(async () => roster = await Read());

        Assert.Null(thrown);
        Assert.NotNull(roster);
        Assert.Equal(RosterSource.TeamMd, roster.Source);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(roster.Warnings).Kind);
        AssertTeamMdFixtureRoster(roster);
        Assert.Equal(SquadRosterReader.BlockState.Malformed, SquadRosterReader.ParseCapabilities(text).State);
    }

    /// <summary>Drops the Role cell from each four-column table row, in the Members section only or in every section.</summary>
    private static string WithoutRoleColumn(string text, bool membersOnly)
    {
        var section = string.Empty;
        return string.Join('\n', text.Split('\n').Select(line =>
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                section = trimmed[3..];
                return line;
            }

            var cells = trimmed.StartsWith('|') ? trimmed.Trim('|').Split('|').Select(cell => cell.Trim()).ToList() : [];
            if (cells.Count != 4 || (membersOnly && section != "Members"))
            {
                return line;
            }

            cells.RemoveAt(1);
            return "| " + string.Join(" | ", cells) + " |";
        }));
    }

    /// <summary>Reverses each table row's cells and adds a Notes column, so no column is where Squad put it.</summary>
    private static string Reorder(string line)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith('|'))
        {
            return line;
        }

        var cells = trimmed.Trim('|').Split('|').Select(cell => cell.Trim()).ToList();
        if (cells.Count != 4)
        {
            return line;
        }

        var extra = cells.All(cell => cell.All(c => c == '-')) ? "---" : cells[0] == "Name" ? "Notes" : "x";
        cells.Reverse();
        cells.Insert(1, extra);
        return "| " + string.Join(" | ", cells) + " |";
    }

    private static string Malformed(string text, string change)
    {
        const string Header = "<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=3 -->";
        string Header2(string replacement) => text.Replace(Header, replacement, StringComparison.Ordinal);
        return change switch
        {
            "no end marker" => text.Replace(SquadRosterReader.EndMarker, string.Empty, StringComparison.Ordinal),
            "two blocks" => text.Replace(SquadRosterReader.EndMarker, SquadRosterReader.EndMarker + "\n" + SquadRosterReader.BeginMarker, StringComparison.Ordinal),
            "no capabilities comment" => Header2(string.Empty),
            "unclosed capabilities comment" => Header2("<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=3"),
            "schema 2" => Header2("<!-- squad:capabilities schema=2 specialists=3 taskTypes=3 hints=3 -->"),
            "unknown status" => Header2("<!-- squad:capabilities schema=1 status=stale specialists=3 taskTypes=3 hints=3 -->"),
            "specialist count too high" => Header2("<!-- squad:capabilities schema=1 specialists=4 taskTypes=3 hints=3 -->"),
            "specialist count not a number" => Header2("<!-- squad:capabilities schema=1 specialists=three taskTypes=3 hints=3 -->"),
            "no specialist count" => Header2("<!-- squad:capabilities schema=1 taskTypes=3 hints=3 -->"),
            "hint count too low" => Header2("<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=2 -->"),
            "repeated attribute" => Header2("<!-- squad:capabilities schema=1 specialists=3 specialists=3 taskTypes=3 hints=3 -->"),
            "row with an extra cell" => text.Replace("| Kane | Test Engineer | edit |", "| Kane | Test Engineer | edit | extra |", StringComparison.Ordinal),
            "row with an empty agent" => text.Replace("| Kane | Test Engineer |", "|  | Test Engineer |", StringComparison.Ordinal),
            "no agent column" => text.Replace("| Agent | Role |", "| Who | Role |", StringComparison.Ordinal),
            "no delimiter row" => Header2("<!-- squad:capabilities schema=1 specialists=2 taskTypes=3 hints=3 -->").Replace("| --- | --- | --- | --- |\n", string.Empty, StringComparison.Ordinal),
            "no specialists section" => text.Replace("### Available specialists", "### Specialists", StringComparison.Ordinal),
            "no routing hints section" => text.Replace("### Routing hints", "### Hints", StringComparison.Ordinal),
            "unclosed capabilities comment ending in an attribute" => Header2("<!-- squad:capabilities schema=1 specialists=3 taskTypes=3 hints=3 x=1"),
            "hint row with a missing cell" => text.Replace("| Test Engineer | Kane |", "| Kane |", StringComparison.Ordinal),
            "no domain column" => text.Replace("| Domain | Route to |", "| Area | Route to |", StringComparison.Ordinal),
            "no route to column" => text.Replace("| Domain | Route to |", "| Domain | Sent to |", StringComparison.Ordinal),
            _ => throw new ArgumentOutOfRangeException(nameof(change), change, "Unknown change."),
        };
    }

    /// <summary>libc, except that <c>fstat</c> fails to bind.</summary>
    private sealed class FailingFStat : RegularFile.IUnixCalls
    {
        public int Open(byte[] path, int flags) => RegularFile.LibcCalls.Instance.Open(path, flags);

        public int FStat(int fd, byte[] buffer, bool isMacOS) => throw new EntryPointNotFoundException("fstat");
    }
}

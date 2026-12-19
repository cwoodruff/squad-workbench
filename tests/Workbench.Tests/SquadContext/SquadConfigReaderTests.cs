using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.IO;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// <c>.squad/config.json</c> is read tolerantly into a typed, read-only view, with SEC-11 names,
/// no echo of rejected values, and SEC-07 confinement (WB-051, FR-15, FR-17, FR-18).
/// </summary>
public sealed class SquadConfigReaderTests : IDisposable
{
    private static readonly TimeSpan HangBound = TimeSpan.FromSeconds(5);

    private static readonly string ConfigFixtures = RepositoryLayout.PathOf("tests", "fixtures", "squad", "config");

    private readonly SquadTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    /// <summary>One expected view per Squad 2.0.0 config fixture (WB-014).</summary>
    public static TheoryData<string> Fixtures =>
    [
        "clients.json",
        "cost-policy-flat.json",
        "cost-policy-nested.json",
        "default-copilot.json",
        "economy-legacy.json",
        "linked-project.json",
        "model-profile.json",
        "models.json",
        "state-external-stub.json",
        "state-local.json",
        "state-orphan.json",
        "state-two-layer.json",
    ];

    /// <summary>AC: all config fixtures parse to the expected view, read from disk through the real reader.</summary>
    [Theory]
    [MemberData(nameof(Fixtures))]
    public async Task EveryConfigFixtureParsesToTheExpectedView(string fixture)
    {
        File.Copy(Path.Combine(ConfigFixtures, fixture), Path.Combine(_tree.SquadDirectory(), "config.json"));

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        var expected = Expected(fixture);
        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Empty(config.Warnings);
        Assert.Equal(expected.DefaultModel, config.DefaultModel);
        Assert.Equal(expected.AgentModelOverrides.OrderBy(pair => pair.Key, StringComparer.Ordinal), config.AgentModelOverrides.OrderBy(pair => pair.Key, StringComparer.Ordinal));
        Assert.Equal(expected.ModelProfile, config.ModelProfile);
        Assert.Equal(expected.EconomyMode, config.EconomyMode);
        Assert.Equal(expected.MaxCategory, config.MaxCategory);
        Assert.Equal(expected.Clients, config.Clients);
        Assert.Equal(expected.StateBackend, config.StateBackend);
        Assert.Equal(expected.TeamRoot, config.TeamRoot);
        Assert.Equal(expected.StateLocation, config.StateLocation);
        Assert.Equal(expected.ProjectKey, config.ProjectKey);
    }

    /// <summary>Every fixture file has an expected view, so a new fixture cannot go untested.</summary>
    [Fact]
    public void EveryConfigFixtureFileIsCovered()
    {
        var files = Directory.EnumerateFiles(ConfigFixtures, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal);

        Assert.Equal(Fixtures.Select(row => row.Data).Order(StringComparer.Ordinal), files);
    }

    [Fact]
    public async Task AnAbsentConfigIsAbsentWithNoWarningAndNoClients()
    {
        _tree.SquadDirectory();

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        Assert.Equal(ConfigStatus.Absent, config.Status);
        Assert.Empty(config.Warnings);
        Assert.Null(config.Clients);
    }

    /// <summary>#57 warns only when <c>clients</c> is present without copilot, so absent and empty must differ.</summary>
    [Theory]
    [InlineData("""{ "version": 1 }""", null)]
    [InlineData("""{ "clients": [] }""", "")]
    [InlineData("""{ "clients": "copilot" }""", "")]
    [InlineData("""{ "clients": ["claude"] }""", "claude")]
    [InlineData("""{ "clients": ["copilot", "Copilot", "claude"] }""", "copilot,claude")]
    public void ClientsAreNullOnlyWhenTheKeyIsAbsent(string json, string? expected)
    {
        var config = Parse(json);

        Assert.Equal(expected?.Split(',', StringSplitOptions.RemoveEmptyEntries), config.Clients);
    }

    /// <summary>AC: an unknown <c>maxCategory</c> is not shown, flat or nested.</summary>
    [Theory]
    [InlineData("""{ "costPolicy": { "maxCategory": "ultra" } }""")]
    [InlineData("""{ "models": { "costPolicy": { "maxCategory": "ultra" } } }""")]
    [InlineData("""{ "costPolicy": { "maxCategory": "Versatile" } }""")]
    [InlineData("""{ "costPolicy": { "maxCategory": 2 } }""")]
    [InlineData("""{ "costPolicy": "versatile" }""")]
    public void AnUnknownMaxCategoryIsNotShown(string json)
    {
        var config = Parse(json);

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(config.MaxCategory);
        Assert.DoesNotContain(config.Warnings, warning => warning.Message.Contains("ultra", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("""{ "costPolicy": { "maxCategory": "powerful" }, "models": { "costPolicy": { "maxCategory": "lightweight" } } }""", CostCategory.Powerful)]
    [InlineData("""{ "costPolicy": { "maxCategory": "ultra" }, "models": { "costPolicy": { "maxCategory": "lightweight" } } }""", CostCategory.Lightweight)]
    public void TheFlatCostPolicyIsReadFirstThenTheNestedOne(string json, CostCategory expected)
    {
        Assert.Equal(expected, Parse(json).MaxCategory);
    }

    [Theory]
    [InlineData("""{ "modelProfile": "turbo" }""")]
    [InlineData("""{ "modelProfile": "Balanced" }""")]
    [InlineData("""{ "modelProfile": 1 }""")]
    [InlineData("""{ "economyMode": "yes" }""")]
    public void OtherUnrecognizedValuesAreIgnoredWithoutEcho(string json)
    {
        var config = Parse(json);

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(config.ModelProfile);
        Assert.Null(config.EconomyMode);
        Assert.Empty(config.Warnings);
    }

    /// <summary>An unrecognized backend is not local (FR-17), and its name is never kept.</summary>
    [Theory]
    [InlineData("""{ "stateBackend": "git-notes" }""")]
    [InlineData("""{ "stateBackend": "LOCAL" }""")]
    [InlineData("""{ "stateBackend": 7 }""")]
    [InlineData("""{ "stateBackend": { "kind": "local" } }""")]
    public void AnUnrecognizedStateBackendIsOther(string json)
    {
        var config = Parse(json);

        Assert.Equal(StateBackendKind.Other, config.StateBackend);
    }

    /// <summary>The three untrusted hints kept for #55. Each test runs once per field, because each field has its own call site.</summary>
    public static TheoryData<string> HintFields => ["teamRoot", "stateLocation", "projectKey"];

    /// <summary>A hint one character over <see cref="SquadConfigReader.MaxHintLength"/> is dropped, not cut.</summary>
    [Theory]
    [MemberData(nameof(HintFields))]
    public void AHintLongerThanTheCapIsDropped(string field)
    {
        var config = ParseHint(field, new string('a', SquadConfigReader.MaxHintLength + 1));

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(HintOf(config, field));
        Assert.Empty(config.Warnings);
    }

    /// <summary>A hint exactly <see cref="SquadConfigReader.MaxHintLength"/> characters long is the boundary and is kept whole.</summary>
    [Theory]
    [MemberData(nameof(HintFields))]
    public void AHintAtTheCapIsKept(string field)
    {
        var hint = new string('a', SquadConfigReader.MaxHintLength);

        var config = ParseHint(field, hint);

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Equal(hint, HintOf(config, field));
    }

    /// <summary>A hint containing a NUL (JSON <c>\u0000</c>) is dropped, so a NUL never reaches a later path or key.</summary>
    [Theory]
    [MemberData(nameof(HintFields))]
    public void AHintContainingANulIsDropped(string field)
    {
        var config = ParseHint(field, "team\0root");

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(HintOf(config, field));
        Assert.Empty(config.Warnings);
    }

    /// <summary>The lower bound is 1 character: an empty hint is dropped, so "present but empty" reads as absent.</summary>
    [Theory]
    [MemberData(nameof(HintFields))]
    public void AnEmptyHintIsDropped(string field)
    {
        var config = ParseHint(field, string.Empty);

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(HintOf(config, field));
        Assert.Empty(config.Warnings);
    }

    [Fact]
    public void ARepeatedKeyIsTakenAtItsLastOccurrenceAsJsonParseDoes()
    {
        var config = Parse("""{ "defaultModel": "first", "defaultModel": "second" }""");

        Assert.Equal("second", config.DefaultModel);
    }

    /// <summary>
    /// A repeated agent key in <c>agentModelOverrides</c> is taken at its last occurrence, as
    /// <c>JSON.parse</c> does: an invalid later model removes the earlier valid one rather than
    /// leaving it in place.
    /// </summary>
    [Theory]
    [InlineData("""{ "agentModelOverrides": { "kane": "gpt-5", "kane": "../x" } }""", null, 1)]
    [InlineData("""{ "agentModelOverrides": { "kane": "gpt-5", "kane": null } }""", null, 1)]
    [InlineData("""{ "agentModelOverrides": { "kane": "../x", "kane": "gpt-5" } }""", "gpt-5", 1)]
    [InlineData("""{ "agentModelOverrides": { "kane": "gpt-5", "kane": "claude-opus-5.5" } }""", "claude-opus-5.5", 0)]
    public void ARepeatedAgentKeyIsTakenAtItsLastOccurrence(string json, string? expected, int warnings)
    {
        var config = Parse(json);

        Assert.Equal(expected, config.AgentModelOverrides.GetValueOrDefault("kane"));
        Assert.Equal(warnings, config.Warnings.Count);
        AssertNoEcho("../x", config);
    }

    [Fact]
    public void AByteOrderMarkIsAccepted()
    {
        byte[] content = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{ "defaultModel": "gpt-5" }""")];

        Assert.Equal("gpt-5", SquadConfigReader.Parse(content).DefaultModel);
    }

    /// <summary>AC: a SEC-11-failing <c>defaultModel</c> is neither shown nor used, and a warning is recorded without the name.</summary>
    [Theory]
    [MemberData(nameof(InvalidNames.Json), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    public void AnInvalidDefaultModelIsDroppedWithAWarning(string value)
    {
        var config = Parse($$"""{ "defaultModel": {{value}}, "agentModelOverrides": { "kane": "claude-opus-5.5" } }""");

        Assert.Equal(ConfigStatus.Read, config.Status);
        Assert.Null(config.DefaultModel);
        Assert.Equal("claude-opus-5.5", config.AgentModelOverrides["kane"]);
        var warning = Assert.Single(config.Warnings);
        Assert.Equal(SquadWarningKind.InvalidName, warning.Kind);
        AssertNoEcho(value, config);
    }

    /// <summary>AC: a SEC-11-failing agent name (an <c>agentModelOverrides</c> key) drops its override with a warning.</summary>
    [Theory]
    [MemberData(nameof(InvalidNames.Clr), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    public void AnInvalidAgentNameDropsItsOverrideWithAWarning(string agent)
    {
        var key = JsonSerializer.Serialize(agent);
        var config = Parse($$"""{ "agentModelOverrides": { {{key}}: "claude-opus-5.5", "kane": "gpt-5" } }""");

        Assert.Equal(["kane"], config.AgentModelOverrides.Keys);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(config.Warnings).Kind);
        AssertNoEcho(agent, config);
    }

    /// <summary>AC: a SEC-11-failing model name (an <c>agentModelOverrides</c> value) drops the override with a warning.</summary>
    [Theory]
    [MemberData(nameof(InvalidNames.Json), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    public void AnInvalidOverrideModelIsDroppedWithAWarning(string value)
    {
        var config = Parse($$"""{ "agentModelOverrides": { "parker": {{value}}, "kane": "gpt-5" } }""");

        Assert.Equal(["kane"], config.AgentModelOverrides.Keys);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(config.Warnings).Kind);
        AssertNoEcho(value, config);
    }

    [Theory]
    [MemberData(nameof(InvalidNames.Json), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    public void AnInvalidHostSlugIsDroppedWithAWarning(string value)
    {
        var config = Parse($$"""{ "clients": ["copilot", {{value}}] }""");

        Assert.Equal(["copilot"], config.Clients);
        Assert.Equal(SquadWarningKind.InvalidName, Assert.Single(config.Warnings).Kind);
        AssertNoEcho(value, config);
    }

    /// <summary>AC: a malformed config yields "unreadable", never throws, and keeps nothing from the file.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{ "defaultModel": "gpt-5", }""")]
    [InlineData("""{ "defaultModel": "gpt-5" /* c */ }""")]
    [InlineData("""{ "defaultModel": "gpt-5" """)]
    [InlineData("[]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    [InlineData("""{ "a": [[[[[[[[[[[[[[[[[[[[1]]]]]]]]]]]]]]]]]]] }""")]
    public async Task AMalformedConfigIsUnreadableAndTheSquadTabKeepsWorking(string content)
    {
        _tree.WriteSquadFile("config.json", content);
        _tree.WriteSquadFile("team.md", "# Team");

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        Assert.Equal(ConfigStatus.Unreadable, config.Status);
        Assert.Null(config.DefaultModel);
        Assert.Null(config.Clients);
        Assert.Empty(config.AgentModelOverrides);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(config.Warnings).Kind);
        await AssertRestOfTheTabStillReads();
    }

    /// <summary>
    /// A file over the cap is unreadable even when its first part is valid JSON on its own (here a
    /// whole object followed by padding), so a cut file is never taken for the whole one.
    /// </summary>
    [Fact]
    public async Task AConfigLargerThanTheCapIsUnreadable()
    {
        _tree.WriteSquadFile("config.json", """{ "defaultModel": "gpt-5" }""" + new string(' ', SquadConfigReader.MaxBytes));

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        Assert.Equal(ConfigStatus.Unreadable, config.Status);
        Assert.Null(config.DefaultModel);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(config.Warnings).Kind);
    }

    /// <summary>
    /// A file that exists but cannot be opened or checked (here: libc lacks <c>fstat</c>, as
    /// glibc before 2.33 does) is unreadable, and the reader returns rather than throws.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeOpenedIsUnreadable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows opens the file without native calls, so the seam is never reached.");
        _tree.WriteSquadFile("config.json", """{ "defaultModel": "gpt-5" }""");

        SquadConfig config;
        using (RegularFile.UseCalls(new FailingFStat()))
        {
            config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);
        }

        Assert.Equal(ConfigStatus.Unreadable, config.Status);
        Assert.Null(config.DefaultModel);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(config.Warnings).Kind);
    }

    /// <summary>
    /// On Windows, a file another process holds open without sharing cannot be opened (a sharing
    /// violation, an <see cref="IOException"/>), so it is unreadable, and the reader returns rather than throws.
    /// </summary>
    [Fact]
    public async Task AFileHeldOpenWithoutSharingIsUnreadableOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows enforces file sharing; macOS and Linux take no lock.");
        var path = _tree.WriteSquadFile("config.json", """{ "defaultModel": "gpt-5" }""");

        SquadConfig config;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);
        }

        Assert.Equal(ConfigStatus.Unreadable, config.Status);
        Assert.Null(config.DefaultModel);
        Assert.Equal(SquadWarningKind.Unreadable, Assert.Single(config.Warnings).Kind);
    }

    /// <summary>AC (SEC-07): <c>config.json</c> linked to a file outside the root is refused with a warning; the sentinel never appears.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AConfigLinkedOutsideTheRootIsRefusedAndTheSentinelNeverAppears()
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "config.json"), Path.Combine(_tree.Outside, "config.json"));
        _tree.WriteSquadFile("team.md", "# Team");

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        AssertRefused(config);
        await AssertRestOfTheTabStillReads();
    }

    /// <summary>AC (SEC-07): a <c>.squad</c> folder linked to a folder outside the root is refused with a warning; the sentinel never appears.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderLinkedOutsideTheRootIsRefusedAndTheSentinelNeverAppears()
    {
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        AssertRefused(config);
    }

    /// <summary>AC (SEC-07, Windows): a <c>.squad</c> junction to a folder outside the root is refused in the same way.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderJunctionOutsideTheRootIsRefusedOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Directory junctions exist only on Windows.");
        SquadTree.CreateJunction(_tree.SquadPath, _tree.Outside);

        var config = await new SquadConfigReader().ReadAsync(_tree.Root, Ct);

        AssertRefused(config);
    }

    /// <summary>A FIFO named <c>config.json</c> is refused, not read and not waited on.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASpecialFileConfigIsRefused()
    {
        var path = Path.Combine(_tree.SquadDirectory(), "config.json");
        using var special = SquadTree.CreateSpecialFile(path);

        // ReadAsync runs synchronously up to the open, so it is started on the thread pool: a
        // blocking open then fails this test within the bound instead of hanging the run.
        var read = Task.Run(() => new SquadConfigReader().ReadAsync(_tree.Root, Ct), Ct);
        var finished = await Task.WhenAny(read, Task.Delay(HangBound, Ct)) == read;
        if (!finished)
        {
            // Opening the FIFO for writing releases a reader blocked in open(2).
            using (new FileStream(path, FileMode.Open, FileAccess.Write))
            {
            }

            await read.WaitAsync(HangBound, Ct);
        }

        Assert.True(finished, $"The read was still blocked on the special file after {HangBound}.");
        var config = await read;
        Assert.Equal(ConfigStatus.Refused, config.Status);
        Assert.Equal(SquadWarningKind.Refused, Assert.Single(config.Warnings).Kind);
    }

    /// <summary>A root whose squad directory is not under its accepted root reads nothing.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadDirectoryOutsideTheAcceptedRootIsRefused()
    {
        var root = new SquadRoot(_tree.Project, _tree.Project, _tree.Outside, SquadRootSource.ProjectLocal);

        AssertRefused(await new SquadConfigReader().ReadAsync(root, Ct));
    }

    /// <summary>
    /// On Windows, a squad directory on another drive than its accepted root reads nothing. The
    /// relative path between them is then rooted (<c>Q:\elsewhere\.squad</c>), not a <c>..</c> path,
    /// so this is the only case that reaches the rooted-path refusal. The drive need not exist:
    /// the refusal is path arithmetic, made before any file is touched.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadDirectoryOnAnotherDriveIsRefusedOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows paths have drives, so only there is the relative path to the squad directory ever rooted.");
        var drive = char.ToUpperInvariant(_tree.Project[0]) == 'Q' ? 'R' : 'Q';
        var root = new SquadRoot(_tree.Project, _tree.Project, $@"{drive}:\elsewhere\.squad", SquadRootSource.ProjectLocal);
        Assert.True(Path.IsPathRooted(Path.GetRelativePath(root.AcceptedRoot, root.SquadDirectory)), "The case must reach the rooted-path refusal.");

        AssertRefused(await new SquadConfigReader().ReadAsync(root, Ct));
    }

    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ARelativeRootIsRefused()
    {
        var root = new SquadRoot("project", "project", Path.Combine("project", ".squad"), SquadRootSource.ProjectLocal);

        AssertRefused(await new SquadConfigReader().ReadAsync(root, Ct));
    }

    [Fact]
    public void TheLocalRootIsTheMarkerFolderAsARealPath()
    {
        var root = _tree.Root;

        Assert.Equal(_tree.Project, root.AcceptedRoot);
        Assert.Equal(_tree.Project, root.ProjectDirectory);
        Assert.Equal(Path.Combine(_tree.Project, ".squad"), root.SquadDirectory);
        Assert.Equal(SquadRootSource.ProjectLocal, root.Source);
        Assert.Throws<ArgumentException>(() => SquadRoot.ForLocalProject(new ProjectInfo(_tree.Project, null, Core.Sessions.ProjectKind.Plain, null)));
    }

    /// <summary>Design review 0: App-facing types are public, the reader is internal and comes from <c>AddWorkbenchCore</c>.</summary>
    [Fact]
    public void TheAppGetsThePublicContractFromAddWorkbenchCore()
    {
        Assert.True(typeof(ISquadConfigReader).IsPublic);
        Assert.True(typeof(SquadConfig).IsPublic);
        Assert.True(typeof(SquadRoot).IsPublic);
        Assert.True(typeof(SquadWarning).IsPublic);
        Assert.False(typeof(SquadConfigReader).IsPublic);
        Assert.False(typeof(ConfinedFile).IsPublic);

        var services = new ServiceCollection();
        services.AddWorkbenchCore();
        using var provider = services.BuildServiceProvider();

        Assert.IsType<SquadConfigReader>(provider.GetRequiredService<ISquadConfigReader>());
    }

    private async Task AssertRestOfTheTabStillReads()
    {
        // The config's outcome does not stop another Squad file under the same root from being read.
        var team = await ConfinedFile.ReadAsync(_tree.Root.AcceptedRoot, [".squad", "team.md"], 1024, Ct);
        Assert.Equal("# Team", Encoding.UTF8.GetString(Assert.IsType<ConfinedRead.Found>(team).Bytes));
    }

    private static void AssertRefused(SquadConfig config)
    {
        Assert.Equal(ConfigStatus.Refused, config.Status);
        Assert.Equal(SquadWarningKind.Refused, Assert.Single(config.Warnings).Kind);
        Assert.Null(config.DefaultModel);
        Assert.Null(config.Clients);
        Assert.Empty(config.AgentModelOverrides);
        Assert.DoesNotContain(SquadTree.Sentinel, Describe(config), StringComparison.Ordinal);
    }

    /// <summary>The rejected value appears nowhere in the result: not as a value, key, or in a warning.</summary>
    private static void AssertNoEcho(string rawOrJson, SquadConfig config)
    {
        var value = rawOrJson.StartsWith('"') ? JsonSerializer.Deserialize<string>(rawOrJson)! : rawOrJson;
        if (value.Length < 2 || Core.Runtime.RuntimeNames.IsValid(value) || value is "true" or "42")
        {
            // Too short, or a word the fixed messages may contain anyway (e.g. "ｆｕｌｌ" is not, but " " is).
            return;
        }

        Assert.DoesNotContain(value, Describe(config), StringComparison.Ordinal);
    }

    private static string Describe(SquadConfig config) =>
        string.Join(
            "\n",
            [
                config.DefaultModel ?? string.Empty,
                .. config.AgentModelOverrides.Select(pair => $"{pair.Key}={pair.Value}"),
                .. config.Clients ?? [],
                config.TeamRoot ?? string.Empty,
                config.StateLocation ?? string.Empty,
                config.ProjectKey ?? string.Empty,
                .. config.Warnings.Select(warning => warning.Message),
            ]);

    private static SquadConfig Parse(string json) => SquadConfigReader.Parse(Encoding.UTF8.GetBytes(json));

    /// <summary>A config with one hint field set; the serializer writes a NUL as <c>\u0000</c>.</summary>
    private static SquadConfig ParseHint(string field, string hint) =>
        Parse($$"""{ "version": 1, {{JsonSerializer.Serialize(field)}}: {{JsonSerializer.Serialize(hint)}} }""");

    private static string? HintOf(SquadConfig config, string field) => field switch
    {
        "teamRoot" => config.TeamRoot,
        "stateLocation" => config.StateLocation,
        "projectKey" => config.ProjectKey,
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Not a hint field."),
    };

    private static SquadConfig Expected(string fixture)
    {
        var none = new Dictionary<string, string>();
        var kane = new Dictionary<string, string> { ["kane"] = "claude-opus-5.5" };
        string[] copilot = ["copilot"];
        string[] copilotClaude = ["copilot", "claude"];
        return fixture switch
        {
            "clients.json" => View(none, clients: copilotClaude),
            "cost-policy-flat.json" => View(none, clients: copilotClaude, maxCategory: CostCategory.Versatile),
            "cost-policy-nested.json" => View(none, clients: copilotClaude, maxCategory: CostCategory.Lightweight),
            "default-copilot.json" => View(none, clients: copilot),
            "economy-legacy.json" => View(none, clients: copilot, economy: true),
            "linked-project.json" => View(none, clients: copilot, teamRoot: "../team"),
            "model-profile.json" => View(kane, clients: copilotClaude, defaultModel: "claude-sonnet-5.5", profile: ModelProfile.Balanced),
            "models.json" => View(kane, clients: copilotClaude, defaultModel: "claude-sonnet-5.5"),
            "state-external-stub.json" => View(none, clients: copilot, backend: StateBackendKind.ExternalStub),
            "state-local.json" => View(none, clients: copilot, backend: StateBackendKind.Local),
            "state-orphan.json" => View(none, clients: copilot, backend: StateBackendKind.Orphan),
            "state-two-layer.json" => View(none, clients: copilot, backend: StateBackendKind.TwoLayer),
            _ => throw new ArgumentOutOfRangeException(nameof(fixture), fixture, "No expected view."),
        };
    }

    private static SquadConfig View(
        Dictionary<string, string> overrides,
        string[] clients,
        string? defaultModel = null,
        ModelProfile? profile = null,
        bool? economy = null,
        CostCategory? maxCategory = null,
        StateBackendKind? backend = null,
        string? teamRoot = null) =>
        new(ConfigStatus.Read, defaultModel, overrides, profile, economy, maxCategory, clients, backend, teamRoot, null, null, []);

    /// <summary>libc, except that <c>fstat</c> fails to bind.</summary>
    private sealed class FailingFStat : RegularFile.IUnixCalls
    {
        public int Open(byte[] path, int flags) => RegularFile.LibcCalls.Instance.Open(path, flags);

        public int FStat(int fd, byte[] buffer, bool isMacOS) => throw new EntryPointNotFoundException("fstat");
    }
}

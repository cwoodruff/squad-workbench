using Workbench.Core.Health;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;
using Workbench.Tests.Architecture;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// #57 (WB-057, decision 1b as amended): the configured hosts come from the project's own
/// <c>.squad/config.json</c>, for local and linked teams alike, through the confined config reader
/// (SEC-07). The reader is health-free (risk 13), which a reach pin proves.
/// </summary>
[Trait("Category", "WB-057")]
public sealed class SquadClientsReaderTests : IDisposable
{
    private static readonly TimeSpan HangBound = TimeSpan.FromSeconds(5);

    private readonly SquadTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ProjectInfo Project => new(_tree.Project, null, ProjectKind.Squad, _tree.Project);

    public void Dispose() => _tree.Dispose();

    [Fact]
    public async Task ALocalProjectsClientsAreRead()
    {
        _tree.WriteSquadFile("config.json", """{ "defaultModel": "gpt-5", "teamRoot": "../elsewhere", "clients": ["claude", "copilot"] }""");

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(ConfigStatus.Read, clients.Status);
        Assert.Equal(["claude", "copilot"], clients.Clients);
    }

    /// <summary>
    /// The captured Squad 2.0.0 linked fixture keeps <c>clients</c> in the project's own config
    /// (<c>squad client sync</c> ran in <c>project/</c>). The team's config is made to disagree, so
    /// reading the followed team would show.
    /// </summary>
    [Fact]
    public async Task ALinkedProjectReadsItsOwnConfigAndNotTheTeams()
    {
        var team = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_tree.Project)!, "team", ".squad")).FullName;
        File.WriteAllText(Path.Combine(team, "config.json"), """{ "version": 1, "clients": ["claude"] }""");
        CopyFixture("linked/project/.github/agents/squad.agent.md", ".github", "agents", "squad.agent.md");
        CopyFixture("linked/project/.squad/config.json", ".squad", "config.json");

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(ConfigStatus.Read, clients.Status);
        Assert.Equal(["copilot"], clients.Clients);
    }

    /// <summary>The other way round: the project says claude, the linked team says copilot; the project wins.</summary>
    [Fact]
    public async Task ALinkedProjectWithoutCopilotIsNotHiddenByTheTeamsConfig()
    {
        var team = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(_tree.Project)!, "team", ".squad")).FullName;
        File.Copy(RepositoryLayout.PathOf("tests", "fixtures", "squad", "linked", "team", ".squad", "config.json"), Path.Combine(team, "config.json"));
        _tree.WriteSquadFile("config.json", """{ "version": 1, "teamRoot": "../team", "clients": ["claude"] }""");

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(["claude"], clients.Clients);
    }

    /// <summary>Decision 1b: null only when the key is absent; <c>[]</c> and <c>null</c> are an empty list.</summary>
    [Theory]
    [InlineData("""{ "version": 1 }""", null)]
    [InlineData("""{ "clients": [] }""", "")]
    [InlineData("""{ "clients": null }""", "")]
    public async Task ClientsAreNullOnlyWhenTheKeyIsAbsent(string json, string? expected)
    {
        _tree.WriteSquadFile("config.json", json);

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(ConfigStatus.Read, clients.Status);
        Assert.Equal(expected?.Split(',', StringSplitOptions.RemoveEmptyEntries), clients.Clients);
    }

    [Fact]
    public async Task AnAbsentConfigHasNoClients()
    {
        _tree.SquadDirectory();

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(new SquadClients(ConfigStatus.Absent, null), clients);
    }

    [Theory]
    [InlineData("""{ "clients": ["claude"] """)]
    [InlineData("[]")]
    public async Task AnUnreadableConfigHasNoClients(string content)
    {
        _tree.WriteSquadFile("config.json", content);

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(new SquadClients(ConfigStatus.Unreadable, null), clients);
    }

    [Fact]
    public async Task AConfigLargerThanTheCapIsUnreadable()
    {
        _tree.WriteSquadFile("config.json", """{ "clients": ["claude"] }""" + new string(' ', SquadConfigReader.MaxBytes));

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(new SquadClients(ConfigStatus.Unreadable, null), clients);
    }

    /// <summary>SEC-07 holds through the narrow reader: a <c>.squad</c> linked outside the project is refused, and the sentinel hosts never appear.</summary>
    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task ASquadFolderLinkedOutsideTheProjectIsRefused()
    {
        Directory.CreateSymbolicLink(_tree.SquadPath, _tree.Outside);

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(new SquadClients(ConfigStatus.Refused, null), clients);
    }

    [Fact]
    [Trait("Security", "SEC-07")]
    public async Task AConfigLinkedOutsideTheProjectIsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadDirectory(), "config.json"), Path.Combine(_tree.Outside, "config.json"));

        var clients = await Reader().ReadAsync(Project, Ct);

        Assert.Equal(new SquadClients(ConfigStatus.Refused, null), clients);
    }

    [Fact]
    public async Task APlainProjectIsRefusedWithAnArgumentExceptionAndNothingIsRead()
    {
        var config = new RecordingConfigReader();

        await Assert.ThrowsAsync<ArgumentException>(() => new SquadClientsReader(config).ReadAsync(new ProjectInfo(_tree.Project, null, ProjectKind.Plain, null), Ct));

        Assert.Empty(config.Roots);
    }

    /// <summary>The reader builds the project's own local root and nothing else.</summary>
    [Fact]
    public async Task TheConfigIsReadFromTheProjectsLocalRoot()
    {
        var config = new RecordingConfigReader();

        await new SquadClientsReader(config).ReadAsync(Project, Ct);

        var root = Assert.Single(config.Roots);
        Assert.Equal(SquadRootSource.ProjectLocal, root.Source);
        Assert.Equal(_tree.Project, root.AcceptedRoot);
        Assert.Equal(_tree.SquadPath, root.SquadDirectory);
    }

    [Fact]
    public async Task AnAlreadyCancelledReadReadsNothing()
    {
        var config = new RecordingConfigReader();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new SquadClientsReader(config).ReadAsync(Project, cts.Token));

        Assert.Empty(config.Roots);
    }

    /// <summary>The caller's token reaches the config read, so cancelling ends a read in flight promptly.</summary>
    [Fact]
    public async Task CancellingEndsAReadInFlight()
    {
        var config = new BlockingConfigReader();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var read = new SquadClientsReader(config).ReadAsync(Project, cts.Token);
        await config.Started.Task.WaitAsync(HangBound, Ct);
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(HangBound, Ct));
    }

    /// <summary>
    /// Guard (b) of the #57 ruling, risk 13: the reader's reach set, walked through interfaces to
    /// their Core implementations, contains no health runner, team-root source, root resolver,
    /// linked-root resolver or document provider, nor anything implementing one, and no process API.
    /// Fail-first: giving the reader any of those, or a process start, fails this test.
    /// </summary>
    [Fact]
    public void TheReaderReachesNoHealthResolverDocumentOrProcess()
    {
        Type[] forbidden =
        [
            typeof(ISquadHealthRunner),
            typeof(ISquadTeamRootSource),
            typeof(ISquadRootResolver),
            typeof(ILinkedRootResolver),
            typeof(ISquadDocumentProvider),
        ];

        var (reached, violations, exempted) = ProcessReach.From(typeof(SquadClientsReader));

        // The walk is live: it crosses the config reader's interface to the confined read.
        Assert.Contains(typeof(SquadConfigReader), reached);
        Assert.Contains(typeof(ConfinedFile), reached);
        Assert.Contains(typeof(SquadRoot), reached);

        var hits = reached
            .Where(type => forbidden.Any(contract => contract.IsAssignableFrom(type)) || ProcessReach.HealthSources.Contains(type))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.True(hits.Count == 0, $"SquadClientsReader reaches [{string.Join("; ", hits)}] (risk 13: it must stay health-free).");
        Assert.Empty(violations);
        Assert.Empty(exempted);
    }

    private static SquadClientsReader Reader() => new(new SquadConfigReader());

    private void CopyFixture(string fixture, params string[] target)
    {
        var path = Path.Combine([_tree.Project, .. target]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(RepositoryLayout.PathOf(["tests", "fixtures", "squad", .. fixture.Split('/')]), path);
    }

    private sealed class RecordingConfigReader : ISquadConfigReader
    {
        public List<SquadRoot> Roots { get; } = [];

        public Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct)
        {
            Roots.Add(root);
            return Task.FromResult(SquadConfig.Empty(ConfigStatus.Absent));
        }
    }

    private sealed class BlockingConfigReader : ISquadConfigReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            throw new InvalidOperationException("Unreachable.");
        }
    }
}

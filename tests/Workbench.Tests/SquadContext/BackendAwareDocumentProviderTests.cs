using System.Collections.Concurrent;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core;
using Workbench.Core.Processes;
using Workbench.Core.SquadContext;
using Workbench.Tests.Architecture;
using Workbench.Tests.Health;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Decisions and history are not presented as current when the project's state backend is not
/// <c>local</c> (WB-054, FR-17, decision 1f). The backend comes from Squad's health metadata, then
/// from <c>config.json</c>; anything unknown fails closed.
/// </summary>
public sealed class BackendAwareDocumentProviderTests : IDisposable
{
    private const string Member = "parker";
    private const string Stale = "STALE-WORKING-TREE-DECISION-91d2";

    private readonly SquadTree _tree = new();

    public BackendAwareDocumentProviderTests()
    {
        _tree.WriteSquadFile("decisions.md", Stale);
        _tree.WriteSquadFile("team.md", $"""
            # Squad Team

            ## Members

            | Name | Role | Charter | Status |
            |------|------|---------|--------|
            | Parker | Backend Developer | `.squad/agents/{Member}/charter.md` | ✅ Active |
            """);
        _tree.WriteSquadFile("routing.md", "inside routing");
        var member = Directory.CreateDirectory(Path.Combine(_tree.SquadPath, "agents", Member)).FullName;
        File.WriteAllText(Path.Combine(member, "charter.md"), "inside charter");
        File.WriteAllText(Path.Combine(member, "history.md"), Stale);
    }

    public static TheoryData<SquadDocumentKind> MutableKinds => [SquadDocumentKind.Decisions, SquadDocumentKind.History];

    public static TheoryData<SquadDocumentKind> ImmutableKinds =>
        [SquadDocumentKind.Team, SquadDocumentKind.Routing, SquadDocumentKind.Config, SquadDocumentKind.Charter];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    /// <summary>
    /// AC 1: the Squad 2.0.0 <c>orphan</c> fixtures (its health report and its <c>config.json</c>)
    /// through the product's composition root and the real health runner. The working tree holds
    /// stale decisions and history; neither is shown, and both are labelled with the backend.
    /// </summary>
    [Theory]
    [MemberData(nameof(MutableKinds))]
    public async Task AnOrphanFixtureProjectNeverShowsTheStaleWorkingTreeDecisionsAsCurrent(SquadDocumentKind kind)
    {
        UseConfigFixture("config/state-orphan.json");
        var cli = new ScriptedCli(Exited(1, Fixture("health/state-orphan.json")));

        var result = await ReadThroughProduct(cli, kind);

        var stored = AssertStoredOn("orphan", result);
        Assert.DoesNotContain(Stale, stored.ToString(), StringComparison.Ordinal);
        Assert.Contains(cli.Calls, call => call.Arguments is ["health", "--json"] && call.WorkingDirectory == _tree.Root.ProjectDirectory);
    }

    /// <summary>AC 1 without the Squad CLI: the <c>orphan</c> config fixture alone still hides the stale copy (spec 2.14 fallback).</summary>
    [Theory]
    [MemberData(nameof(MutableKinds))]
    public async Task AnOrphanFixtureProjectWithoutTheSquadCliStillHidesTheStaleCopy(SquadDocumentKind kind)
    {
        UseConfigFixture("config/state-orphan.json");
        var cli = new ScriptedCli(ProcessRunResult.NotStarted(ProcessOutcome.NotFound, "squad was not found."));

        var result = await ReadThroughProduct(cli, kind);

        Assert.DoesNotContain(Stale, AssertStoredOn("orphan", result).ToString(), StringComparison.Ordinal);
    }

    /// <summary>AC 2: the label names the backend Squad reports, with a fixed name, and the explanation names it too.</summary>
    [Theory]
    [InlineData("orphan")]
    [InlineData("two-layer")]
    [InlineData("external-stub")]
    public async Task TheLabelNamesTheBackendSquadReports(string backend)
    {
        var stored = AssertStoredOn(backend, await Create(Reports(backend)).ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));

        Assert.Contains($"the {backend} state backend", stored.Explanation, StringComparison.Ordinal);
    }

    /// <summary>AC 2 from the Squad 2.0.0 config fixtures when Squad reports no backend.</summary>
    [Theory]
    [InlineData("config/state-orphan.json", "orphan")]
    [InlineData("config/state-two-layer.json", "two-layer")]
    [InlineData("config/state-external-stub.json", "external-stub")]
    public async Task TheLabelNamesTheBackendInTheConfigFixture(string fixture, string backend)
    {
        UseConfigFixture(fixture);

        var result = await Create(Reports(null)).ReadAsync(_tree.Root, Request(SquadDocumentKind.History), Ct);

        Assert.Contains($"the {backend} state backend", AssertStoredOn(backend, result).Explanation, StringComparison.Ordinal);
    }

    /// <summary>
    /// A guard beside AC 3, not its proof. AC 3 is met because the optional <c>squad-state</c> git
    /// read is not implemented (risk 10; PO decision: PR #244 narrows its process-walk test claim).
    /// <para>
    /// What this test proves: starting from the provider, the static walk reaches the Workbench.Core
    /// types named in a reached type's IL or signatures (generic arguments and element types included,
    /// closures and state machines walked with the type that wrote them), plus every Core type that
    /// implements a reached interface or derives from a reached abstract class. None of those types
    /// references <c>System.Diagnostics</c> or <c>Workbench.Core.Processes</c>, except one pinned
    /// edge: <c>SquadHealthRunner.StateBackendSource</c> calling
    /// <see cref="Workbench.Core.Health.ISquadHealthRunner.RunAsync"/> (<c>squad health --json</c>,
    /// SEC-13), which the test asserts is the only exempted member. The provider's constructors take,
    /// and its fields hold, only Core interfaces. No Core type outside the walk calls a reached
    /// constructor, method or field whose declared parameter or field type contains a delegate type.
    /// </para>
    /// <para>
    /// Accepted residual gap (what the walk does not see). Given to a reached type other than the
    /// provider, whose inputs are not pinned: N1, a delegate wrapped in a non-delegate generic such
    /// as <c>Lazy&lt;T&gt;</c>; N3, a delegate passed as <c>object</c> and cast back; N5, a delegate
    /// resolved from an <c>IServiceProvider</c>. And N2, a Core subclass of a reached non-sealed,
    /// non-abstract Core class, built outside the walk (only interfaces and abstract classes are
    /// followed to their implementations). Reflection and types outside Workbench.Core given in
    /// through DI are not seen either.
    /// </para>
    /// </summary>
    [Fact]
    public void NoReachedCoreTypeReferencesAProcessApiExceptThePinnedHealthEdge()
    {
        var (reached, violations, exempted) = ProcessReach.From(typeof(BackendAwareDocumentProvider));

        // The walk is live: it crosses interfaces to their implementations and walks into the health source.
        Assert.Contains(typeof(SquadDocumentProvider), reached);
        Assert.Contains(typeof(SquadConfigReader), reached);
        Assert.Contains(typeof(SquadRosterReader), reached);
        Assert.Contains(ProcessReach.HealthSource, reached);
        Assert.Contains(typeof(Workbench.Core.Health.HealthMetadata), reached);

        // The exemption is one edge, not the health source's whole body.
        Assert.Equal(typeof(Workbench.Core.Health.ISquadHealthRunner).GetMethod(nameof(Workbench.Core.Health.ISquadHealthRunner.RunAsync)), Assert.Single(exempted));
        Assert.Empty(violations);
    }

    /// <summary>The walk itself: the health runner is not exempt when reached any other way than its state-backend source.</summary>
    [Fact]
    public void TheProcessWalkFlagsTheHealthRunnerItself()
    {
        var (_, violations, _) = ProcessReach.From(typeof(Workbench.Core.Health.SquadHealthRunner));

        Assert.Contains(violations, violation => violation.Contains("-> Workbench.Core.Processes.", StringComparison.Ordinal));
    }

    /// <summary>
    /// Decision 1f: health metadata wins over <c>config.json</c>. The Squad 2.0.0 external-stub
    /// fixtures disagree (health says <c>local</c>, config says <c>external-stub</c>): health wins.
    /// </summary>
    [Fact]
    public async Task HealthMetadataWinsOverTheConfigFixtureThatDisagrees()
    {
        UseConfigFixture("config/state-external-stub.json");
        var cli = new ScriptedCli(Exited(0, Fixture("health/state-external-stub.json")));

        var result = await ReadThroughProduct(cli, SquadDocumentKind.Decisions);

        Assert.Equal(Stale, Assert.IsType<SquadDocumentResult.Found>(result).Content);
    }

    /// <summary>Health wins the other way too: Squad reports orphan while config says local.</summary>
    [Fact]
    public async Task ANonLocalBackendFromHealthWinsOverALocalConfig()
    {
        UseConfigFixture("config/state-local.json");

        AssertStoredOn("orphan", await Create(Reports("orphan")).ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));
    }

    /// <summary>With Squad reporting no backend, a local, missing or absent <c>stateBackend</c> reads the working tree.</summary>
    [Theory]
    [InlineData("config/state-local.json")]
    [InlineData("config/default-copilot.json")]
    [InlineData(null)]
    public async Task ALocalBackendReadsTheWorkingTree(string? fixture)
    {
        if (fixture is not null)
        {
            UseConfigFixture(fixture);
        }

        var result = await Create(Reports(null)).ReadAsync(_tree.Root, Request(SquadDocumentKind.History), Ct);

        Assert.Equal(Stale, Assert.IsType<SquadDocumentResult.Found>(result).Content);
    }

    /// <summary>Fail closed: a config file that is not valid JSON leaves the backend unknown, so nothing is shown as current.</summary>
    [Theory]
    [MemberData(nameof(MutableKinds))]
    public async Task AnUnreadableConfigWithoutHealthHidesTheWorkingTreeCopy(SquadDocumentKind kind)
    {
        _tree.WriteSquadFile("config.json", "{ not json");

        var result = await Create(Reports(null)).ReadAsync(_tree.Root, Request(kind), Ct);

        Assert.Contains("could not be read", AssertStoredOn("unknown", result).Explanation, StringComparison.Ordinal);
    }

    /// <summary>Fail closed: a config file linked outside the root is refused (SEC-07), so the backend is unknown.</summary>
    [Theory]
    [MemberData(nameof(MutableKinds))]
    public async Task ARefusedConfigWithoutHealthHidesTheWorkingTreeCopy(SquadDocumentKind kind)
    {
        File.CreateSymbolicLink(Path.Combine(_tree.SquadPath, "config.json"), Path.Combine(_tree.Outside, "config.json"));

        var result = await Create(Reports(null)).ReadAsync(_tree.Root, Request(kind), Ct);

        Assert.DoesNotContain(SquadTree.Sentinel, AssertStoredOn("unknown", result).ToString(), StringComparison.Ordinal);
    }

    /// <summary>Fail closed: a backend name Squad 2.0 does not define, or a different case, is not local. The name is not echoed.</summary>
    [Theory]
    [InlineData("git-notes")]
    [InlineData("Local")]
    [InlineData("LOCAL")]
    public async Task AnUnrecognizedBackendFromSquadHidesTheWorkingTreeCopy(string backend)
    {
        var stored = AssertStoredOn("unrecognized", await Create(Reports(backend)).ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));

        Assert.DoesNotContain(backend, stored.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Fail closed for config too: an unknown or non-string <c>stateBackend</c> is not local, and its value is not echoed.</summary>
    [Theory]
    [InlineData("""{ "stateBackend": "evil-backend" }""")]
    [InlineData("""{ "stateBackend": 7 }""")]
    public async Task AnUnrecognizedBackendInConfigHidesTheWorkingTreeCopy(string config)
    {
        _tree.WriteSquadFile("config.json", config);

        var stored = AssertStoredOn("unrecognized", await Create(Reports(null)).ReadAsync(_tree.Root, Request(SquadDocumentKind.History), Ct));

        Assert.DoesNotContain("evil", stored.ToString(), StringComparison.Ordinal);
    }

    /// <summary>For a backend that is not local, the working-tree file is never opened: the local provider is not called.</summary>
    [Theory]
    [MemberData(nameof(MutableKinds))]
    public async Task ABackendResultNeverReadsTheWorkingTreeFile(SquadDocumentKind kind)
    {
        var inner = new SquadDocumentProvider(new SquadRosterReader());
        var local = new CountingProvider(inner);

        var result = await new BackendAwareDocumentProvider(local, inner, new SquadConfigReader(), Reports("orphan")).ReadAsync(_tree.Root, Request(kind), Ct);

        AssertStoredOn("orphan", result);
        Assert.Equal(0, local.Calls);
    }

    /// <summary>Team, routing, config and charters are not mutable state: read from the working tree whatever the backend, without asking Squad.</summary>
    [Theory]
    [MemberData(nameof(ImmutableKinds))]
    public async Task OtherDocumentsAreReadFromTheWorkingTreeWhateverTheBackend(SquadDocumentKind kind)
    {
        UseConfigFixture("config/state-orphan.json");
        var source = Reports("orphan");

        var result = await Create(source).ReadAsync(_tree.Root, Request(kind), Ct);

        Assert.IsType<SquadDocumentResult.Found>(result);
        Assert.Equal(0, source.Calls);
    }

    /// <summary>A malformed decisions or history request is not labelled: the local provider refuses it as before.</summary>
    [Theory]
    [InlineData(SquadDocumentKind.Decisions, Member)]
    [InlineData(SquadDocumentKind.History, null)]
    [InlineData(SquadDocumentKind.History, "")]
    public async Task AMalformedRequestIsStillRefused(SquadDocumentKind kind, string? memberId)
    {
        var source = Reports("orphan");

        var result = await Create(source).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, memberId), Ct);

        Assert.Equal(SquadDocumentRefusal.InvalidRequest, Assert.IsType<SquadDocumentResult.Refused>(result).Reason);
        Assert.Equal(0, source.Calls);
    }

    /// <summary>
    /// Bishop R1, risk 8: a traversal id under a backend that is not local is refused exactly as
    /// the local provider refuses it (here, not on the roster), never labelled as stored on the
    /// backend, and Squad is not asked for the backend.
    /// </summary>
    [Theory]
    [InlineData("../../.ssh")]
    [InlineData("a/b")]
    [InlineData("..")]
    public async Task ATraversalHistoryIdUnderABackendIsRefusedNotLabelled(string memberId)
    {
        var source = Reports("orphan");
        var request = new SquadDocumentRequest(SquadDocumentKind.History, memberId);

        var result = await Create(source).ReadAsync(_tree.Root, request, Ct);

        await AssertRefusedAsTheLocalProviderRefuses(SquadDocumentRefusal.NotOnRoster, request, result, new SquadRosterReader());
        Assert.Equal(0, source.Calls);
    }

    /// <summary>
    /// Bishop R1, decision 1d as amended: an id the roster does not list exactly (including a
    /// different case) is refused as not on the roster under every backend that is not local.
    /// </summary>
    [Theory]
    [InlineData("orphan", "not-on-roster")]
    [InlineData("two-layer", "not-on-roster")]
    [InlineData("external-stub", "not-on-roster")]
    [InlineData("git-notes", "not-on-roster")]
    [InlineData("orphan", "Parker")]
    public async Task AnOffRosterHistoryIdUnderABackendIsRefusedNotLabelled(string backend, string memberId)
    {
        var source = Reports(backend);
        var request = new SquadDocumentRequest(SquadDocumentKind.History, memberId);

        var result = await Create(source).ReadAsync(_tree.Root, request, Ct);

        await AssertRefusedAsTheLocalProviderRefuses(SquadDocumentRefusal.NotOnRoster, request, result, new SquadRosterReader());
        Assert.Equal(0, source.Calls);
    }

    /// <summary>
    /// Risk 8, second line: a roster that bypassed SEC-11 and lists a traversal id still cannot get
    /// it labelled under a backend; it is refused as outside the root, as the local provider does.
    /// </summary>
    [Fact]
    public async Task ARosterTraversalIdUnderABackendIsRefusedAsOutsideTheRoot()
    {
        const string Traversal = "../../.ssh";
        var roster = new FixedRosterReader(Traversal);
        var source = Reports("orphan");
        var local = new SquadDocumentProvider(roster);
        var request = new SquadDocumentRequest(SquadDocumentKind.History, Traversal);

        var result = await new BackendAwareDocumentProvider(local, local, new SquadConfigReader(), source).ReadAsync(_tree.Root, request, Ct);

        await AssertRefusedAsTheLocalProviderRefuses(SquadDocumentRefusal.OutsideRoot, request, result, roster);
        Assert.Equal(0, source.Calls);
    }

    /// <summary>Through the product (composition root, real health runner): a traversal history id under the orphan backend is refused and starts no <c>squad health</c> run.</summary>
    [Fact]
    public async Task ThroughTheProductATraversalHistoryIdIsRefusedAndStartsNoHealthRun()
    {
        UseConfigFixture("config/state-orphan.json");
        var cli = new ScriptedCli(Exited(1, Fixture("health/state-orphan.json")));
        using var provider = Product(cli);

        var result = await provider.GetRequiredService<ISquadDocumentProvider>()
            .ReadAsync(_tree.Root, new SquadDocumentRequest(SquadDocumentKind.History, "../../.ssh"), Ct);

        Assert.Equal(SquadDocumentRefusal.NotOnRoster, Assert.IsType<SquadDocumentResult.Refused>(result).Reason);
        Assert.Empty(cli.Calls);
    }

    /// <summary>The health runner shut down under the call (its own cancellation, not the caller's): Squad is unavailable, so the config decides.</summary>
    [Fact]
    public async Task AHealthRunnerShutDownMidCallFallsBackToTheConfig()
    {
        UseConfigFixture("config/state-orphan.json");
        var source = new FakeBackendSource(_ => throw new OperationCanceledException("The runner was disposed."));

        AssertStoredOn("orphan", await Create(source).ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));
    }

    /// <summary>The health runner was already disposed: as above, the config decides.</summary>
    [Fact]
    public async Task ADisposedHealthRunnerFallsBackToTheConfig()
    {
        UseConfigFixture("config/state-two-layer.json");
        var source = new FakeBackendSource(_ => throw new ObjectDisposedException("SquadHealthRunner"));

        AssertStoredOn("two-layer", await Create(source).ReadAsync(_tree.Root, Request(SquadDocumentKind.History), Ct));
    }

    /// <summary>
    /// The caller's own cancellation is not mistaken for an unavailable Squad: it ends the call, and
    /// the config is not consulted (the config reader here ignores cancellation, so only the filter
    /// on the catch can stop the fallback).
    /// </summary>
    [Fact]
    public async Task TheCallersCancellationIsNotSwallowed()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var source = new FakeBackendSource(token =>
        {
            cancel.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<string?>("local");
        });
        var config = new FakeConfigReader();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new BackendAwareDocumentProvider(Local(), Local(), config, source)
                .ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), cancel.Token));
        Assert.Equal(0, config.Calls);
    }

    /// <summary>
    /// The product's provider is the backend-aware one, over the real health runner, and only the
    /// backend name leaves health. The linked-team decorator (WB-055) wraps it.
    /// </summary>
    [Fact]
    public async Task TheProductProviderAsksTheHealthRunnerForTheBackend()
    {
        var cli = new ScriptedCli(Exited(1, Fixture("health/state-two-layer.json")));
        using var provider = Product(cli);

        Assert.IsType<LinkedTeamDocumentProvider>(provider.GetRequiredService<ISquadDocumentProvider>());
        AssertStoredOn("two-layer", await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));
    }

    /// <summary>
    /// A health fixture as Squad would print it for this test's project: its placeholder project
    /// folder (<c>/workspace/&lt;name&gt;/project</c>) is the tree's project, so the linked-team decorator
    /// (WB-055) sees a local team.
    /// </summary>
    private byte[] Fixture(string relative) => System.Text.Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(
        File.ReadAllText(HealthReportParserTests.FixturePath(relative)),
        "/workspace/[a-z-]+/project",
        System.Text.Json.JsonEncodedText.Encode(_tree.Project).ToString()));

    private static ProcessRunResult Exited(int code, byte[] stdout) => new(ProcessOutcome.Exited, code, stdout, string.Empty, null);

    private static SquadDocumentRequest Request(SquadDocumentKind kind) =>
        new(kind, kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? Member : null);

    private static FakeBackendSource Reports(string? backend) => new(_ => Task.FromResult(backend));

    private static SquadDocumentProvider Local() => new(new SquadRosterReader());

    private static BackendAwareDocumentProvider Create(ISquadStateBackendSource source)
    {
        var local = Local();
        return new(local, local, new SquadConfigReader(), source);
    }

    private static ServiceProvider Product(ISquadCliRunner cli)
    {
        var services = new ServiceCollection();
        services.AddSingleton(cli);
        services.AddWorkbenchCore();
        return services.BuildServiceProvider();
    }

    /// <summary>The result is labelled with exactly this backend name and says nothing of the stale copy or a path.</summary>
    private static SquadDocumentResult.StoredOnBackend AssertStoredOn(string backendName, SquadDocumentResult result)
    {
        var stored = Assert.IsType<SquadDocumentResult.StoredOnBackend>(result);
        Assert.Equal(SquadDocumentStatus.StoredOnBackend, stored.Status);
        Assert.Equal(backendName, stored.BackendName);
        Assert.DoesNotContain(Stale, stored.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain(Path.DirectorySeparatorChar.ToString(), stored.Explanation, StringComparison.Ordinal);
        return stored;
    }

    /// <summary>The result is the local provider's own refusal for the same request, with this reason.</summary>
    private async Task AssertRefusedAsTheLocalProviderRefuses(
        SquadDocumentRefusal reason, SquadDocumentRequest request, SquadDocumentResult result, ISquadRosterReader roster)
    {
        var expected = await new SquadDocumentProvider(roster).ReadAsync(_tree.Root, request, Ct);
        Assert.Equal(reason, Assert.IsType<SquadDocumentResult.Refused>(expected).Reason);
        Assert.Equal(expected, Assert.IsType<SquadDocumentResult.Refused>(result));
    }

    private void UseConfigFixture(string relative) =>
        _tree.WriteSquadFile("config.json", File.ReadAllText(HealthReportParserTests.FixturePath(relative)));

    private async Task<SquadDocumentResult> ReadThroughProduct(ISquadCliRunner cli, SquadDocumentKind kind)
    {
        using var provider = Product(cli);
        return await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(_tree.Root, Request(kind), Ct);
    }

    private sealed class FakeBackendSource(Func<CancellationToken, Task<string?>> answer) : ISquadStateBackendSource
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<string?> ReadStateBackendAsync(string projectDirectory, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return answer(ct);
        }
    }

    /// <summary>A config reader that reports <c>orphan</c> and, unlike the real one, ignores cancellation.</summary>
    private sealed class FakeConfigReader : ISquadConfigReader
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<SquadConfig> ReadAsync(SquadRoot root, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return Task.FromResult(SquadConfig.Empty(ConfigStatus.Read) with { StateBackend = StateBackendKind.Orphan });
        }
    }

    /// <summary>A roster reader that lists one member with the given id, as a roster that bypassed SEC-11 would.</summary>
    private sealed class FixedRosterReader(string id) : ISquadRosterReader
    {
        public Task<SquadRoster> ReadAsync(SquadRoot root, CancellationToken ct) =>
            Task.FromResult(new SquadRoster(RosterSource.TeamMd, [new SquadMember("Member", null, null, [], id)], []));
    }

    private sealed class CountingProvider(ISquadDocumentProvider inner) : ISquadDocumentProvider
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            return inner.ReadAsync(root, request, ct);
        }
    }

    /// <summary>Answers <c>--version</c> with 2.0.0 and anything else with the given result.</summary>
    private sealed class ScriptedCli(ProcessRunResult health) : ISquadCliRunner
    {
        private readonly ConcurrentQueue<(IReadOnlyList<string> Arguments, string WorkingDirectory)> _calls = new();

        public IReadOnlyList<(IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls => [.. _calls];

        public Task<ProcessRunResult> RunAsync(IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
        {
            _calls.Enqueue((arguments, workingDirectory));
            return Task.FromResult(arguments is ["--version"]
                ? new ProcessRunResult(ProcessOutcome.Exited, 0, Encoding.UTF8.GetBytes("2.0.0\n"), string.Empty, null)
                : health);
        }
    }
}

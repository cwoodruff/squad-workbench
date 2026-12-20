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
    /// AC 3: the optional <c>squad-state</c> git read is not implemented (risk 10), so it needs no
    /// timeout or cap: the provider starts no process at all. Nothing it or its nested types
    /// reference is in <c>System.Diagnostics</c> or <c>Workbench.Core.Processes</c>.
    /// </summary>
    [Fact]
    public void TheGitReadIsNotImplementedSoTheProviderStartsNoProcess()
    {
        var types = IlReferences.TypesOf(typeof(BackendAwareDocumentProvider).Assembly)
            .Where(type => IlReferences.Owner(type) == typeof(BackendAwareDocumentProvider))
            .ToList();
        var targets = types
            .SelectMany(IlReferences.Referenced)
            .Select(reference => reference.Member as Type ?? reference.Member.DeclaringType)
            .OfType<Type>()
            .Select(type => type.Namespace ?? string.Empty)
            .ToList();

        Assert.NotEmpty(types);
        Assert.Contains(typeof(ISquadConfigReader).Namespace, targets);
        Assert.DoesNotContain(targets, ns => ns.StartsWith("System.Diagnostics", StringComparison.Ordinal));
        Assert.DoesNotContain(targets, ns => ns == typeof(ISquadCliRunner).Namespace);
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
        var local = new CountingProvider(new SquadDocumentProvider(new SquadRosterReader()));

        var result = await new BackendAwareDocumentProvider(local, new SquadConfigReader(), Reports("orphan")).ReadAsync(_tree.Root, Request(kind), Ct);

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
        var result = await Create(Reports("orphan")).ReadAsync(_tree.Root, new SquadDocumentRequest(kind, memberId), Ct);

        Assert.Equal(SquadDocumentRefusal.InvalidRequest, Assert.IsType<SquadDocumentResult.Refused>(result).Reason);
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
            () => new BackendAwareDocumentProvider(new SquadDocumentProvider(new SquadRosterReader()), config, source)
                .ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), cancel.Token));
        Assert.Equal(0, config.Calls);
    }

    /// <summary>The product's provider is the backend-aware one, over the real health runner, and only the backend name leaves health.</summary>
    [Fact]
    public async Task TheProductProviderAsksTheHealthRunnerForTheBackend()
    {
        var cli = new ScriptedCli(Exited(1, Fixture("health/state-two-layer.json")));
        using var provider = Product(cli);

        Assert.IsType<BackendAwareDocumentProvider>(provider.GetRequiredService<ISquadDocumentProvider>());
        AssertStoredOn("two-layer", await provider.GetRequiredService<ISquadDocumentProvider>().ReadAsync(_tree.Root, Request(SquadDocumentKind.Decisions), Ct));
    }

    private static byte[] Fixture(string relative) => File.ReadAllBytes(HealthReportParserTests.FixturePath(relative));

    private static ProcessRunResult Exited(int code, byte[] stdout) => new(ProcessOutcome.Exited, code, stdout, string.Empty, null);

    private static SquadDocumentRequest Request(SquadDocumentKind kind) =>
        new(kind, kind is SquadDocumentKind.Charter or SquadDocumentKind.History ? Member : null);

    private static FakeBackendSource Reports(string? backend) => new(_ => Task.FromResult(backend));

    private static BackendAwareDocumentProvider Create(ISquadStateBackendSource source) =>
        new(new SquadDocumentProvider(new SquadRosterReader()), new SquadConfigReader(), source);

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

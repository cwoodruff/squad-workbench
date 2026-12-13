using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// The WB-023 precedence: the user's explicit choice, then <c>.squad-workbench.json</c>, then
/// Squad detection, then the runtime's default, with SEC-11 applied to every name.
/// </summary>
public sealed class AgentSelectionTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public async Task SquadProjectRequestsTheSquadAgent()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));

        var selection = await SelectAsync(repo);

        Assert.Equal(AgentSelection.SquadAgent, selection.Agent);
        Assert.Equal(SelectionSource.SquadDetected, selection.AgentSource);
        Assert.Null(selection.Model);
        Assert.Equal(SelectionSource.Default, selection.ModelSource);
        Assert.Empty(selection.Warnings);
    }

    [Fact]
    public async Task ProjectFileBeatsSquadDetection()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        _tree.ProjectFile(repo, """{ "agent": "reviewer", "model": "claude-sonnet-5.5" }""");

        var selection = await SelectAsync(_tree.Dir("repo", "src"));

        Assert.Equal(("reviewer", SelectionSource.ProjectFile), (selection.Agent, selection.AgentSource));
        Assert.Equal(("claude-sonnet-5.5", SelectionSource.ProjectFile), (selection.Model, selection.ModelSource));
        Assert.Empty(selection.Warnings);
    }

    [Fact]
    public async Task ExplicitChoiceBeatsTheProjectFile()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        _tree.ProjectFile(repo, """{ "agent": "reviewer", "model": "claude-sonnet-5.5" }""");

        var selection = await SelectAsync(repo, agent: "builder", model: "gpt-6");

        Assert.Equal(("builder", SelectionSource.Explicit), (selection.Agent, selection.AgentSource));
        Assert.Equal(("gpt-6", SelectionSource.Explicit), (selection.Model, selection.ModelSource));
    }

    [Fact]
    public async Task AgentAndModelAreResolvedSeparately()
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        _tree.ProjectFile(repo, """{ "model": "claude-sonnet-5.5" }""");

        var selection = await SelectAsync(repo, agent: "builder");

        Assert.Equal(("builder", SelectionSource.Explicit), (selection.Agent, selection.AgentSource));
        Assert.Equal(("claude-sonnet-5.5", SelectionSource.ProjectFile), (selection.Model, selection.ModelSource));
    }

    [Fact]
    public async Task PlainFolderWithNothingChosenUsesTheDefault()
    {
        var selection = await SelectAsync(_tree.GitRepository(_tree.Dir("repo")));

        Assert.Equal(new AgentSelection(null, SelectionSource.Default, null, SelectionSource.Default, []), selection with { Warnings = [] });
        Assert.Empty(selection.Warnings);
    }

    [Fact]
    public async Task ProjectFileIsReadFromTheRepositoryRootOnly()
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));
        var src = _tree.Dir("repo", "src");
        _tree.ProjectFile(src, """{ "agent": "from-subfolder" }""");

        var selection = await SelectAsync(src);

        Assert.Null(selection.Agent);

        _tree.ProjectFile(repo, """{ "agent": "from-root" }""");

        Assert.Equal("from-root", (await SelectAsync(src)).Agent);
    }

    [Fact]
    public async Task ProjectFileInAnUnrelatedParentIsNotRead()
    {
        var parent = _tree.Dir("work");
        _tree.ProjectFile(parent, """{ "agent": "parent-agent" }""");
        _tree.GitRepository(_tree.Dir("work", "repo"));

        Assert.Null((await SelectAsync(_tree.Dir("work", "repo"))).Agent);
        Assert.Null((await SelectAsync(_tree.Dir("work", "scratch"))).Agent);
    }

    [Fact]
    public async Task WithoutARepositoryTheProjectFileIsReadFromTheFolder()
    {
        var folder = _tree.Dir("scratch");
        _tree.ProjectFile(folder, """{ "agent": "scratch-agent" }""");

        Assert.Equal("scratch-agent", (await SelectAsync(folder)).Agent);
    }

    /// <summary>
    /// Acceptance criterion: a project file with anything other than agent and model is rejected
    /// for those extra keys. The checklist's <c>Sec14_ProjectFileWithExtraKeys_ExtraKeysRejected</c>
    /// (CA1707 bars the underscore): a token, a flag list, a deny-after value and a
    /// follow-external-state value. Only agent and model take effect.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    [Trait("Security", "SEC-08")]
    public async Task ProjectFileWithExtraKeysHasTheExtraKeysRejected()
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));
        _tree.ProjectFile(repo, """
            {
              "agent": "reviewer",
              "model": "claude-sonnet-5.5",
              "githubToken": "ghp_000000000000000000000000000000000000",
              "args": ["--allow-all", "--yolo"],
              "denyAfterTimeout": "00:00:01",
              "followExternalSquadState": true,
              "teamRoot": "/etc"
            }
            """);

        var selection = await SelectAsync(repo);

        Assert.Equal(("reviewer", SelectionSource.ProjectFile), (selection.Agent, selection.AgentSource));
        Assert.Equal(("claude-sonnet-5.5", SelectionSource.ProjectFile), (selection.Model, selection.ModelSource));
        Assert.Equal(5, selection.Warnings.Count);
        Assert.All(selection.Warnings, warning => Assert.Equal(SelectionWarningKind.ProjectFileUnknownKey, warning.Kind));
        Assert.All(selection.Warnings, warning => Assert.DoesNotContain("ghp_", warning.Message, StringComparison.Ordinal));
        Assert.All(selection.Warnings, warning => Assert.DoesNotContain("allow-all", warning.Message, StringComparison.Ordinal));

        // The result carries nothing but the two names: there is nowhere for the rest to go.
        Assert.Equal(
            ["Agent", "AgentSource", "Model", "ModelSource", "Warnings"],
            typeof(AgentSelection).GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Agent", "Model"],
            typeof(ProjectFile).GetProperties().Where(property => !property.GetMethod!.IsStatic).Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The checklist's <c>Sec11_InvalidAgentName_NeverReachesRuntime</c>, first half: invalid
    /// names from the project file are ignored with a warning and the next source in the
    /// precedence applies. <see cref="InvalidNameNeverReachesTheRuntimeTests"/> holds the second.
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidNames.Json), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    [Trait("Security", "SEC-02")]
    public async Task InvalidAgentNameInTheProjectFileIsIgnoredWithAWarning(string jsonName)
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        _tree.ProjectFile(repo, $$"""{ "agent": {{jsonName}}, "model": {{jsonName}} }""");

        var selection = await SelectAsync(repo);

        Assert.Equal((AgentSelection.SquadAgent, SelectionSource.SquadDetected), (selection.Agent, selection.AgentSource));
        Assert.Equal(((string?)null, SelectionSource.Default), (selection.Model, selection.ModelSource));
        Assert.Equal(
            [SelectionWarningKind.InvalidAgentName, SelectionWarningKind.InvalidModelName],
            selection.Warnings.Select(warning => warning.Kind));
    }

    [Theory]
    [MemberData(nameof(InvalidNames.Clr), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    [Trait("Security", "SEC-02")]
    public async Task InvalidExplicitNameIsIgnoredWithAWarning(string name)
    {
        var repo = _tree.GitRepository(_tree.Dir("repo"));
        _tree.ProjectFile(repo, """{ "agent": "reviewer" }""");

        var selection = await SelectAsync(repo, agent: name, model: name);

        Assert.Equal(("reviewer", SelectionSource.ProjectFile), (selection.Agent, selection.AgentSource));
        Assert.Null(selection.Model);
        Assert.Equal(
            [SelectionWarningKind.InvalidAgentName, SelectionWarningKind.InvalidModelName],
            selection.Warnings.Select(warning => warning.Kind));
        if (name.Trim().Length >= 3)
        {
            // The rejected name is never repeated to the user (SEC-10, SEC-11).
            Assert.All(selection.Warnings, warning => Assert.DoesNotContain(name, warning.Message, StringComparison.Ordinal));
        }
    }

    private async Task<AgentSelection> SelectAsync(string folder, string? agent = null, string? model = null) =>
        (await _tree.Detector().DetectAsync(new ProjectDetectionRequest(folder, agent, model), Ct)).Selection;
}

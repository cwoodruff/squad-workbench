using System.Text;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// <c>.squad-workbench.json</c> is size-capped and parsed strictly, and may set agent and model
/// only (WB-023, SEC-14, M1 design review).
/// </summary>
public sealed class ProjectFileTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    public void AgentAndModelAreRead()
    {
        var warnings = new List<SelectionWarning>();

        var file = Parse("""{ "agent": "reviewer", "model": "claude-sonnet-5.5" }""", warnings);

        Assert.Equal(new ProjectFile("reviewer", "claude-sonnet-5.5"), file);
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "agent": null, "model": null }""")]
    public void AnEmptyObjectSetsNothing(string json)
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, Parse(json, warnings));
        Assert.Empty(warnings);
    }

    [Fact]
    public void AByteOrderMarkIsAccepted()
    {
        var warnings = new List<SelectionWarning>();
        byte[] content = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("""{ "agent": "reviewer" }""")];

        Assert.Equal("reviewer", ProjectFile.Parse(content, warnings).Agent);
        Assert.Empty(warnings);
    }

    /// <summary>Strict parsing: one bad thing and nothing in the file is used.</summary>
    [Theory]
    [InlineData("""{ "agent": "reviewer", }""")]
    [InlineData("""{ "agent": "reviewer" /* comment */ }""")]
    [InlineData("// comment\n{ \"agent\": \"reviewer\" }")]
    [InlineData("""{ "agent": "reviewer", "agent": "other" }""")]
    [InlineData("""{ "agent": "reviewer" } { "agent": "other" }""")]
    [InlineData("""["reviewer"]""")]
    [InlineData("\"reviewer\"")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("{ agent: 'reviewer' }")]
    [InlineData("""{ "agent": "reviewer", "x": [[[[["deep"]]]]] }""")]
    [Trait("Security", "SEC-14")]
    public void AMalformedFileIsIgnoredEntirely(string json)
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, Parse(json, warnings));
        Assert.Equal(SelectionWarningKind.ProjectFileInvalid, Assert.Single(warnings).Kind);
    }

    [Fact]
    public void InvalidUtf8IsIgnoredEntirely()
    {
        var warnings = new List<SelectionWarning>();
        byte[] content = [.. Encoding.UTF8.GetBytes("""{ "agent": "re"""), 0xC3, 0x28, .. Encoding.UTF8.GetBytes("\" }")];

        Assert.Same(ProjectFile.Empty, ProjectFile.Parse(content, warnings));
        Assert.Equal(SelectionWarningKind.ProjectFileInvalid, Assert.Single(warnings).Kind);
    }

    /// <summary>Keys are matched exactly: <c>Agent</c> is not <c>agent</c>, and is never read.</summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void KeysAreCaseSensitive()
    {
        var warnings = new List<SelectionWarning>();

        var file = Parse("""{ "Agent": "reviewer", "MODEL": "gpt-6" }""", warnings);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, warning => Assert.Equal(SelectionWarningKind.ProjectFileUnknownKey, warning.Kind));
    }

    /// <summary>An unknown key is named only when its name is plain; anything else is not echoed.</summary>
    [Fact]
    [Trait("Security", "SEC-14")]
    public void AnUnknownKeyWithAnOddNameIsNotEchoed()
    {
        var warnings = new List<SelectionWarning>();

        Parse("""{ "token": "x", "\u001b[2Jhidden key": "y" }""", warnings);

        Assert.Equal(2, warnings.Count);
        Assert.Contains("\"token\"", warnings[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain("hidden", warnings[1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\u001b', warnings[1].Message);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task AFileOverTheCapIsIgnoredEntirely()
    {
        var repo = _tree.Dir("repo");
        var padding = new string(' ', ProjectFile.MaxBytes);
        _tree.ProjectFile(repo, "{ \"agent\": \"reviewer\"" + padding + "}");
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(SelectionWarningKind.ProjectFileTooLarge, Assert.Single(warnings).Kind);
    }

    [Fact]
    public async Task AFileAtTheCapIsRead()
    {
        var repo = _tree.Dir("repo");
        const string Json = "{ \"agent\": \"reviewer\" }";
        _tree.ProjectFile(repo, Json[..^1] + new string(' ', ProjectFile.MaxBytes - Json.Length) + "}");
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Equal("reviewer", file.Agent);
        Assert.Empty(warnings);
    }

    [Fact]
    public async Task AnAbsentFileSetsNothingWithoutAWarning()
    {
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, await ProjectFile.ReadAsync(_tree.Dir("repo"), warnings, Ct));
        Assert.Empty(warnings);
    }

    /// <summary>
    /// A link could point anywhere on the machine, for example at a file of secrets, so it is not
    /// opened at all, whether or not its target exists.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Security", "SEC-14")]
    public async Task ALinkIsNotFollowed(bool targetExists)
    {
        var repo = _tree.Dir("repo");
        var target = Path.Combine(_tree.Dir("elsewhere"), "outside.json");
        if (targetExists)
        {
            File.WriteAllText(target, """{ "agent": "outside" }""");
        }

        File.CreateSymbolicLink(Path.Combine(repo, ProjectFile.FileName), target);
        var warnings = new List<SelectionWarning>();

        var file = await ProjectFile.ReadAsync(repo, warnings, Ct);

        Assert.Same(ProjectFile.Empty, file);
        Assert.Equal(SelectionWarningKind.ProjectFileNotRegular, Assert.Single(warnings).Kind);
    }

    [Fact]
    [Trait("Security", "SEC-14")]
    public async Task ADirectoryIsNotRead()
    {
        var repo = _tree.Dir("repo");
        Directory.CreateDirectory(Path.Combine(repo, ProjectFile.FileName));
        var warnings = new List<SelectionWarning>();

        Assert.Same(ProjectFile.Empty, await ProjectFile.ReadAsync(repo, warnings, Ct));
        Assert.Equal(SelectionWarningKind.ProjectFileNotRegular, Assert.Single(warnings).Kind);
    }

    [Fact]
    public async Task ARelativeDirectoryIsRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => ProjectFile.ReadAsync("repo", [], Ct));
    }

    private static ProjectFile Parse(string json, List<SelectionWarning> warnings) =>
        ProjectFile.Parse(Encoding.UTF8.GetBytes(json), warnings);
}

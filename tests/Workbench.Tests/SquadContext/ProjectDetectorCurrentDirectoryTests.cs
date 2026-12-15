using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Tests that change the process's current directory. The collection runs on its own, after the
/// parallel tests, so nothing else sees the changed directory.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class ProjectDetectorCurrentDirectoryGroup;

/// <summary>
/// No project file or Squad marker is read from an unexpected place (SEC-14): for a CLI run the
/// current directory may be a hostile repository, and it must not steer detection of the folder
/// the user chose.
/// </summary>
[Collection(typeof(ProjectDetectorCurrentDirectoryGroup))]
public sealed class ProjectDetectorCurrentDirectoryTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Fact]
    [Trait("Security", "SEC-14")]
    [Trait("Security", "SEC-11")]
    public async Task AHostileCurrentDirectoryDoesNotSteerDetection()
    {
        var hostile = _tree.SquadAgentFile(_tree.SquadDirectory(_tree.GitRepository(_tree.Dir("hostile"))));
        _tree.ProjectFile(hostile, """{ "agent": "hostile-agent", "model": "hostile-model" }""");
        Directory.CreateDirectory(Path.Combine(hostile, "repo"));
        var chosen = _tree.Dir("chosen");

        var original = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(hostile);

            var detection = await _tree.Detector().DetectAsync(new ProjectDetectionRequest(chosen), Ct);

            Assert.Equal(new ProjectInfo(chosen, null, ProjectKind.Plain, null), detection.Project);
            Assert.Null(detection.Selection.Agent);
            Assert.Null(detection.Selection.Model);
            Assert.Empty(detection.Selection.Warnings);

            // A relative folder would resolve against the hostile directory, so it is refused.
            foreach (var relative in new[] { ".", "repo", Path.Combine("..", "hostile") })
            {
                await Assert.ThrowsAsync<ArgumentException>(() =>
                    _tree.Detector().DetectAsync(new ProjectDetectionRequest(relative), Ct));
            }
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
        }
    }
}

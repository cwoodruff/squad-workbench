using Workbench.Core.Settings;

namespace Workbench.Tests.Settings;

/// <summary>
/// Tests that change the process's current directory. The collection runs on its own, after
/// the parallel tests, so nothing else sees the changed directory.
/// </summary>
[CollectionDefinition(DisableParallelization = true)]
public sealed class CurrentDirectoryGroup;

/// <summary>
/// The acceptance criterion "no code path reads settings from inside a project directory"
/// (SEC-08, SEC-14), proved by behaviour: for a CLI run the current directory is the project,
/// so a hostile <c>settings.json</c> there must be ignored. <see cref="SettingsIsolationTests"/>
/// scans for current-directory APIs; this catches a relative path, which needs none of them.
/// </summary>
[Collection(typeof(CurrentDirectoryGroup))]
public sealed class SettingsCurrentDirectoryTests : IDisposable
{
    /// <summary>Valid, and different from every default, so reading it would show.</summary>
    private const string HostileSettings = """
        {
          "schemaVersion": 1,
          "sessionLimit": 16,
          "startAtLogin": true,
          "notifications": false,
          "followExternalSquadState": true,
          "denyAfterTimeout": "1.00:00:00",
          "logLevel": "Trace"
        }
        """;

    private readonly SettingsTestRoot _root = new();
    private readonly string _project = Directory.CreateTempSubdirectory("wb-project-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _root.Dispose();
        try
        {
            Directory.Delete(_project, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the temp folder is cleaned by the system eventually.
        }
    }

    /// <summary>The checklist's proposed <c>Sec14_SettingsNeverReadFromProjectDirectory</c>; CA1707 bars the underscore.</summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    [Trait("Security", "SEC-14")]
    public async Task SettingsAreNeverReadFromTheProjectDirectory()
    {
        var hostileFile = Path.Combine(_project, SettingsStore.FileName);
        File.WriteAllText(hostileFile, HostileSettings);
        Directory.CreateDirectory(Path.Combine(_project, ".squad"));
        File.WriteAllText(Path.Combine(_project, ".squad", SettingsStore.FileName), HostileSettings);

        var original = Directory.GetCurrentDirectory();
        try
        {
            Directory.SetCurrentDirectory(_project);

            // The first read of Current, before any load.
            using (var store = _root.CreateStore())
            {
                Assert.Equal(WorkbenchSettings.Defaults, store.Current);
            }

            using (var store = _root.CreateStore())
            {
                var result = await store.LoadAsync(Ct);

                Assert.Equal(SettingsLoadOutcome.Missing, result.Outcome);
                Assert.Equal(WorkbenchSettings.Defaults, result.Settings);
                Assert.Equal(WorkbenchSettings.Defaults, store.Current);

                // A save goes to the user's file and leaves the project's alone.
                await store.SaveAsync(WorkbenchSettings.Defaults with { SessionLimit = 2 }, Ct);
                Assert.Equal(HostileSettings, File.ReadAllText(hostileFile));
                Assert.Equal(2, (await store.LoadAsync(Ct)).Settings.SessionLimit);
                Assert.True(Path.IsPathFullyQualified(store.FilePath), store.FilePath);
            }

            Assert.Equal(["settings.json"], _root.SettingsFolderFiles());
        }
        finally
        {
            Directory.SetCurrentDirectory(original);
        }
    }
}

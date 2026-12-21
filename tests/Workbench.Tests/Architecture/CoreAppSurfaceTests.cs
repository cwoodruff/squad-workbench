using Microsoft.Extensions.Options;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;
using Workbench.Core.SquadContext;
using Workbench.Tests.App;

namespace Workbench.Tests.Architecture;

/// <summary>
/// #163: the App consumes Core's project detector, user directories and settings store through
/// public contracts. The implementations stay internal and are registered by
/// <c>AddWorkbenchCore</c>; the App gets no InternalsVisibleTo (M3 design review, ground rules).
/// </summary>
public sealed class CoreAppSurfaceTests
{
    public static TheoryData<Type> AppFacingContracts =>
    [
        typeof(IProjectDetector),
        typeof(ProjectDetectionRequest),
        typeof(ProjectDetection),
        typeof(ProjectInfo),
        typeof(AgentSelection),
        typeof(SelectionSource),
        typeof(SelectionWarning),
        typeof(SelectionWarningKind),
        typeof(ISquadClientsReader),
        typeof(SquadClients),
        typeof(IUserDirectories),
        typeof(ISettingsStore),
        typeof(WorkbenchSettings),
        typeof(SettingsLoadResult),
        typeof(SettingsLoadOutcome),
    ];

    public static TheoryData<Type> Implementations =>
    [
        typeof(ProjectDetector),
        typeof(ProjectFile),
        typeof(SquadClientsReader),
        typeof(UserDirectories),
        typeof(SettingsStore),
    ];

    [Theory]
    [MemberData(nameof(AppFacingContracts))]
    public void AppFacingContractsArePublic(Type type) =>
        Assert.True(type.IsPublic, $"{type.Name} must be public so Workbench.App can use it without InternalsVisibleTo (#163).");

    [Theory]
    [MemberData(nameof(Implementations))]
    public void ImplementationsStayInternal(Type type) =>
        Assert.False(type.IsVisible, $"{type.Name} is an implementation: keep it internal and register it in AddWorkbenchCore.");

    /// <summary>
    /// #250: <see cref="SquadRoot.ForLocalProject"/> was public only while the Squad tab had no
    /// <see cref="ISquadRootResolver"/>. The App must get its root from the resolver, so building a
    /// local root stays inside Core. Widening it again needs an amendment of decisions 1b and 1g.
    /// </summary>
    [Fact]
    public void ForLocalProjectStaysInternal()
    {
        var method = typeof(SquadRoot).GetMethod(
            nameof(SquadRoot.ForLocalProject),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
            [typeof(ProjectInfo)]);

        Assert.NotNull(method);
        Assert.False(method.IsPublic, "SquadRoot.ForLocalProject must not be public: the App resolves its root through ISquadRootResolver (#250).");
        Assert.True(method.IsAssembly, "SquadRoot.ForLocalProject must be internal (#250).");
    }

    [Fact]
    public void StartSessionRequestCarriesAModel() =>
        Assert.True(typeof(StartSessionRequest).GetProperty(nameof(StartSessionRequest.Model))?.GetMethod?.IsPublic);

    [Fact]
    public void TheAppCompositionResolvesCoresImplementations()
    {
        using var host = new TestAppHost();

        Assert.IsType<ProjectDetector>(host.Get<IProjectDetector>());
        Assert.Same(host.Root.Directories, host.Get<IUserDirectories>());
        Assert.IsType<SettingsStore>(host.Get<ISettingsStore>());
        Assert.IsType<SquadClientsReader>(host.Get<ISquadClientsReader>());
        Assert.Same(host.Get<IProjectDetector>(), host.Get<IProjectDetector>());
        Assert.Equal(host.Get<ISettingsStore>().Current, host.Get<IOptionsMonitor<WorkbenchSettings>>().CurrentValue);
    }

    [Fact]
    public async Task TheRegisteredDetectorFindsASquadProject()
    {
        // Outside any repository, the walk covers only the folder itself, so the real home
        // directory the registered detector uses is never reached.
        var folder = Directory.CreateTempSubdirectory("wb-163-");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder.FullName, ".squad"));
            using var host = new TestAppHost();

            var detection = await host.Get<IProjectDetector>().DetectAsync(
                new ProjectDetectionRequest(folder.FullName),
                TestContext.Current.CancellationToken);

            Assert.Equal(ProjectKind.Squad, detection.Project.Kind);
            Assert.Equal(AgentSelection.SquadAgent, detection.Selection.Agent);
            Assert.Equal(SelectionSource.SquadDetected, detection.Selection.AgentSource);
            Assert.Null(detection.Selection.Model);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}

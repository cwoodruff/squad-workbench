using System.Collections.Concurrent;
using Workbench.App.Threading;
using Workbench.App.ViewModels.Squad;
using Workbench.Core.Health;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// The detector, the three Squad readers and the health runner in one fake, recording every call in
/// order, so a test can prove what the Squad tab read and when (WB-056).
/// </summary>
internal sealed class FakeSquad : IProjectDetector, ISquadRosterReader, ISquadConfigReader, ISquadDocumentProvider, ISquadHealthRunner
{
    private readonly ConcurrentQueue<string> _calls = new();

    /// <summary>The project kind the detector reports.</summary>
    public ProjectKind Kind { get; set; } = ProjectKind.Squad;

    /// <summary>The folder the detector reports as holding the Squad marker; a real temporary folder by default, so the root resolves.</summary>
    public string MarkerDirectory { get; set; } = Path.GetTempPath();

    /// <summary>When set, the detector throws this.</summary>
    public Exception? DetectThrows { get; set; }

    /// <summary>When set, every reader and the health runner throw this.</summary>
    public Exception? ReadThrows { get; set; }

    public SquadRoster Roster { get; set; } = new(RosterSource.TeamMd, [], []);

    public SquadConfig Config { get; set; } = Configs.Empty(ConfigStatus.Absent);

    public Func<SquadDocumentRequest, SquadDocumentResult> Documents { get; set; } =
        request => new SquadDocumentResult.Found($"{request.Kind} {request.MemberId}", Truncated: false);

    public HealthResult Health { get; set; } = new(true, null, "2.0.0", true, [], null);

    /// <summary>Every call, in order: "detect", "roster", "config", "health:&lt;dir&gt;", "document:&lt;kind&gt;:&lt;member&gt;".</summary>
    public IReadOnlyList<string> Calls => [.. _calls];

    /// <summary>The roots the readers were given.</summary>
    public ConcurrentQueue<SquadRoot> Roots { get; } = new();

    public Task<ProjectDetection> DetectAsync(ProjectDetectionRequest request, CancellationToken ct)
    {
        _calls.Enqueue("detect");
        if (DetectThrows is { } exception)
        {
            throw exception;
        }

        var marker = Kind == ProjectKind.Squad ? MarkerDirectory : null;
        return Task.FromResult(new ProjectDetection(
            new ProjectInfo(request.ChosenFolder, null, Kind, marker),
            new AgentSelection(null, SelectionSource.Default, null, SelectionSource.Default, [])));
    }

    Task<SquadRoster> ISquadRosterReader.ReadAsync(SquadRoot root, CancellationToken ct) => Answer("roster", root, () => Roster);

    Task<SquadConfig> ISquadConfigReader.ReadAsync(SquadRoot root, CancellationToken ct) => Answer("config", root, () => Config);

    public Task<SquadDocumentResult> ReadAsync(SquadRoot root, SquadDocumentRequest request, CancellationToken ct) =>
        Answer($"document:{request.Kind}:{request.MemberId}", root, () => Documents(request));

    public Task<HealthResult> RunAsync(string projectDir, CancellationToken ct)
    {
        _calls.Enqueue("health:" + projectDir);
        return ReadThrows is { } exception ? Task.FromException<HealthResult>(exception) : Task.FromResult(Health);
    }

    private Task<T> Answer<T>(string call, SquadRoot root, Func<T> result)
    {
        _calls.Enqueue(call);
        Roots.Enqueue(root);
        return ReadThrows is { } exception ? Task.FromException<T>(exception) : Task.FromResult(result());
    }
}

/// <summary>Config values for Squad tab tests.</summary>
internal static class Configs
{
    public static SquadConfig Empty(ConfigStatus status) =>
        new(status, null, new Dictionary<string, string>(), null, null, null, null, null, null, null, null, []);
}

/// <summary>Builds and drives Squad tab view models in tests.</summary>
internal static class SquadTabs
{
    public static SquadTabViewModel For(IUiDispatcher ui, FakeSquad? squad = null)
    {
        squad ??= new FakeSquad();
        return new SquadTabViewModel(squad, squad, squad, squad, squad, ui);
    }

    /// <summary>Runs posted work until <paramref name="done"/> holds or 30 s pass.</summary>
    public static void Settle(ManualUiDispatcher ui, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!done() && DateTime.UtcNow < deadline)
        {
            ui.Drain();
            Thread.Sleep(5);
        }

        ui.Drain();
        Assert.True(done(), "the Squad tab did not settle");
    }

    public static void Settle(ManualUiDispatcher ui, Task task) => Settle(ui, () => task.IsCompleted);
}

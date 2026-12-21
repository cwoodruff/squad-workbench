using System.Collections.Concurrent;
using Workbench.App.Threading;
using Workbench.App.ViewModels.Squad;
using Workbench.Core.Health;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// The detector, the root resolver, the three Squad readers and the health runner in one fake,
/// recording every call in order, so a test can prove what the Squad tab read and when (WB-056, #250).
/// </summary>
internal sealed class FakeSquad : IProjectDetector, ISquadRootResolver, ISquadRosterReader, ISquadConfigReader, ISquadDocumentProvider, ISquadHealthRunner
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

    /// <summary>
    /// When set, the resolver's answer for the detected project. By default it answers as Core does
    /// for a local team: <see cref="SquadRootResolution.Local"/> with the marker folder as a real path,
    /// and an <see cref="ArgumentException"/> for a marker that is not fully qualified.
    /// </summary>
    public Func<ProjectInfo, SquadRootResolution?>? Resolution { get; set; }

    /// <summary>When set, the resolver throws this.</summary>
    public Exception? ResolveThrows { get; set; }

    /// <summary>When set, the resolver answers with this, given the token it was called with (after recording the call).</summary>
    public Func<ProjectInfo, CancellationToken, Task<SquadRootResolution>>? ResolveWith { get; set; }

    public SquadRoster Roster { get; set; } = new(RosterSource.TeamMd, [], []);

    public SquadConfig Config { get; set; } = Configs.Empty(ConfigStatus.Absent);

    public Func<SquadDocumentRequest, SquadDocumentResult> Documents { get; set; } =
        request => new SquadDocumentResult.Found($"{request.Kind} {request.MemberId}", Truncated: false);

    public HealthResult Health { get; set; } = new(true, null, "2.0.0", true, [], null);

    /// <summary>
    /// The hosts reader the tab is given (#57). A separate fake, so <see cref="Calls"/> still lists only
    /// the team reads, the resolver and health: the hosts are the project's own, read on their own path.
    /// </summary>
    public FakeClients Hosts { get; } = new();

    /// <summary>Every call, in order: "detect", "resolve", "roster", "config", "health:&lt;dir&gt;", "document:&lt;kind&gt;:&lt;member&gt;".</summary>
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

    public Task<SquadRootResolution> ResolveAsync(ProjectInfo project, CancellationToken ct)
    {
        _calls.Enqueue("resolve");
        if (ResolveWith is { } answer)
        {
            return answer(project, ct);
        }

        if (ResolveThrows is { } exception)
        {
            return Task.FromException<SquadRootResolution>(exception);
        }

        if (Resolution is { } resolution)
        {
            return Task.FromResult(resolution(project)!);
        }

        if (project.SquadMarkerDirectory is not { } marker || !Path.IsPathFullyQualified(marker))
        {
            return Task.FromException<SquadRootResolution>(new ArgumentException("The project has no Squad marker directory.", nameof(project)));
        }

        return Task.FromResult<SquadRootResolution>(new SquadRootResolution.Local(LocalRoot(marker)));
    }

    /// <summary>A project-local root for <paramref name="folder"/>, built as Core builds one.</summary>
    public static SquadRoot LocalRoot(string folder)
    {
        var real = RealPath.Resolve(folder);
        return new SquadRoot(real, real, Path.Combine(real, SquadRoot.SquadDirectoryName), SquadRootSource.ProjectLocal);
    }

    /// <summary>A followed root for the linked team folder <paramref name="folder"/>, shaped as Core's resolver hands one out.</summary>
    public static SquadRoot FollowedRoot(string folder)
    {
        var real = RealPath.Resolve(folder);
        return new SquadRoot(real, real, Path.Combine(real, SquadRoot.SquadDirectoryName), SquadRootSource.LinkedFollowed);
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

/// <summary>
/// An <see cref="ISquadClientsReader"/> for Squad tab tests: it records each project it is asked
/// about and the token it was given, and answers with <see cref="Answer"/>, throws <see cref="Throws"/>,
/// or defers to <see cref="With"/>. After <see cref="Close"/>, a call is also recorded in
/// <see cref="CallsAfterClose"/> and fails, so a test can show that disposing the tab starts no read.
/// </summary>
internal sealed class FakeClients : ISquadClientsReader
{
    private readonly ConcurrentQueue<ProjectInfo> _projects = new();
    private readonly ConcurrentQueue<CancellationToken> _tokens = new();
    private readonly ConcurrentQueue<ProjectInfo> _afterClose = new();
    private volatile bool _closed;

    public SquadClients Answer { get; set; } = new(ConfigStatus.Absent, null);

    public Exception? Throws { get; set; }

    /// <summary>When set, answers with this, given the token it was called with (after recording the call).</summary>
    public Func<ProjectInfo, CancellationToken, Task<SquadClients>>? With { get; set; }

    /// <summary>The projects asked about, in order.</summary>
    public IReadOnlyList<ProjectInfo> Projects => [.. _projects];

    /// <summary>The tokens the reads were given, in order.</summary>
    public IReadOnlyList<CancellationToken> Tokens => [.. _tokens];

    /// <summary>Calls made after <see cref="Close"/>: a read the disposed tab started.</summary>
    public IReadOnlyList<ProjectInfo> CallsAfterClose => [.. _afterClose];

    /// <summary>From now on every call is a failure, recorded in <see cref="CallsAfterClose"/>.</summary>
    public void Close() => _closed = true;

    public Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct)
    {
        _projects.Enqueue(project);
        _tokens.Enqueue(ct);
        if (_closed)
        {
            _afterClose.Enqueue(project);
            return Task.FromException<SquadClients>(new InvalidOperationException("The tab read the hosts after it was disposed."));
        }

        if (With is { } answer)
        {
            return answer(project, ct);
        }

        return Throws is { } exception ? Task.FromException<SquadClients>(exception) : Task.FromResult(Answer);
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
        return new SquadTabViewModel(squad, squad, squad, squad.Hosts, squad, squad, squad, ui);
    }

    /// <summary>
    /// Runs posted work until <paramref name="task"/> has completed, waking on each post or on the
    /// task itself (<see cref="ManualUiDispatcher.RunUntil"/>), then runs what is left.
    /// </summary>
    public static void Settle(ManualUiDispatcher ui, Task task)
    {
        ui.RunUntil(task);
        ui.Drain();
    }
}

using System.Collections.Frozen;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Workbench.App.Threading;
using Workbench.Core.Approvals;
using Workbench.Core.Health;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels.Squad;

/// <summary>One label and value in the model summary.</summary>
internal sealed record SquadSummaryRow(string Name, string Value);

/// <summary>
/// The Squad tab of the session detail screen (WB-056, spec 2.11, FR-13 to FR-16): the roster with
/// roles and its source, the team, decisions, routing and config documents, each member's charter
/// and history, the model summary and Squad health.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>The tab is offered only when <see cref="IProjectDetector"/> says the session's
/// folder is in a Squad project (AC 1). Detection is the only thing done before the tab is
/// opened.</description></item>
/// <item><description>Nothing else is read until the tab is opened (<see cref="IsOpen"/>): then
/// <see cref="ISquadRootResolver"/> decides where the team lives, and the roster, the config and
/// health are read there. Each document is read the first time its own tab is opened. The root is
/// resolved only on that load path, never during detection, because resolving can start
/// <c>squad health</c> (risk 13).</description></item>
/// <item><description>A team linked from outside the project is read from the root the resolver
/// followed. When it followed none, the tab shows the resolver's explanation and reads nothing:
/// the project's own roster and config are not the team's (WB-055, SEC-08).</description></item>
/// <item><description>The hosts line (WB-057, FR-18) is read through <see cref="ISquadClientsReader"/>
/// from the project's own config, for a local and a linked team alike: <c>clients</c> belongs to the
/// project, not the team (decisions 1b and 1g as amended for #57). It is read on the load path only,
/// once the root has been resolved, and not when the resolver failed. Any failure shows the hosts as
/// unknown and no warning.</description></item>
/// <item><description>All file access is Core's (<see cref="ISquadRootResolver"/>, <see cref="ISquadRosterReader"/>,
/// <see cref="ISquadConfigReader"/>, <see cref="ISquadClientsReader"/>, <see cref="ISquadDocumentProvider"/>) under its confinement
/// rules; health is <see cref="ISquadHealthRunner"/>. This class opens no file and starts no
/// process.</description></item>
/// <item><description>Every string from the repository is escaped and shown as plain text, never
/// markup (SEC-10).</description></item>
/// </list>
/// Call members on the UI thread only; reads run off it and post their results back.
/// </remarks>
internal sealed partial class SquadTabViewModel : ObservableObject, IDisposable
{
    internal const string NotOpenedText = "The team is read when this tab is opened.";
    internal const string ReadingRosterText = "Reading the roster…";
    internal const string RootUnreadableText = "The squad directory could not be resolved, so nothing was read.";
    internal const string RosterFailedText = "The roster could not be read.";
    internal const string ConfigFailedText = "config.json could not be read.";
    internal const string LinkedNotReadText = "Nothing is read: this project's Squad team is linked from a folder outside the project.";
    internal const string NotSet = "Not set";
    internal const string HostsUnknownText = "Unknown (config.json was not read)";

    private readonly IProjectDetector _detector;
    private readonly ISquadRootResolver _resolver;
    private readonly ISquadConfigReader _config;
    private readonly ISquadClientsReader _clients;
    private readonly ISquadRosterReader _roster;
    private readonly ISquadDocumentProvider _documents;
    private readonly ISquadHealthRunner _health;
    private readonly IUiDispatcher _ui;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly CancellationToken _token;
    private readonly TaskCompletionSource<SquadRootResolution?> _root = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ProjectInfo? _project;
    private Task? _detection;
    private Task? _load;

    public SquadTabViewModel(
        IProjectDetector detector,
        ISquadRootResolver resolver,
        ISquadConfigReader config,
        ISquadClientsReader clients,
        ISquadRosterReader roster,
        ISquadDocumentProvider documents,
        ISquadHealthRunner health,
        IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(clients);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(ui);
        _detector = detector;
        _resolver = resolver;
        _config = config;
        _clients = clients;
        _roster = roster;
        _documents = documents;
        _health = health;
        _ui = ui;
        _token = _cancellation.Token;

        Team = Document("team.md", SquadDocumentRequest.For(SquadDocumentKind.Team));
        Decisions = Document("decisions.md", SquadDocumentRequest.For(SquadDocumentKind.Decisions));
        Routing = Document("routing.md", SquadDocumentRequest.For(SquadDocumentKind.Routing));
        Config = Document("config.json", SquadDocumentRequest.For(SquadDocumentKind.Config));
        foreach (var document in TeamDocuments)
        {
            document.PropertyChanged += OnDocumentChanged;
        }
    }

    /// <summary>True when the session's folder is in a Squad project. The tab is hidden otherwise.</summary>
    [ObservableProperty]
    public partial bool IsSquadProject { get; private set; }

    /// <summary>
    /// The roster's member Ids, raised once the roster has been read (WB-058, Ripley's ruling on #268).
    /// Raised only on the UI thread, inside the post in <c>LoadRosterAsync</c> that sets
    /// <see cref="Members"/>, so it never fires before the tab is opened (risk 13). The set is frozen and
    /// compares case-insensitively; a failed roster or one without Ids gives an empty set.
    /// </summary>
    public event Action<IReadOnlySet<string>>? RosterChanged;

    /// <summary>Bound to the tab: true while the user has it open. The first time it is set, the team is read.</summary>
    public bool IsOpen
    {
        get;
        set
        {
            if (!SetProperty(ref field, value) || !value)
            {
                return;
            }

            UiThread.Assert(_ui);
            StartLoad();
        }
    }

    /// <summary>
    /// Text about the tab as a whole: not opened, the squad directory could not be resolved, or the
    /// resolver's explanation of a linked team (escaped, SEC-10). Null otherwise.
    /// </summary>
    [ObservableProperty]
    public partial string? StatusText { get; private set; } = NotOpenedText;

    /// <summary>Which file the roster came from, in words (FR-13).</summary>
    [ObservableProperty]
    public partial string RosterSource { get; private set; } = NotOpenedText;

    /// <summary>The members, in file order.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SquadMemberViewModel> Members { get; private set; } = [];

    /// <summary>What the roster reader ignored or refused, as app text without the rejected values.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> RosterWarnings { get; private set; } = [];

    /// <summary>The charter or history the user opened last; null until one is opened.</summary>
    [ObservableProperty]
    public partial SquadDocumentViewModel? MemberDocument { get; private set; }

    /// <summary>The team document.</summary>
    public SquadDocumentViewModel Team { get; }

    /// <summary>The decisions document (on a non-local backend, #54 says it is kept there).</summary>
    public SquadDocumentViewModel Decisions { get; }

    /// <summary>The routing document.</summary>
    public SquadDocumentViewModel Routing { get; }

    /// <summary>The raw config document, shown under the model summary.</summary>
    public SquadDocumentViewModel Config { get; }

    /// <summary>The model summary (FR-15): default model, profile, cost ceiling, legacy economy mode.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SquadSummaryRow> ModelSummary { get; private set; } = [];

    /// <summary>Per-member model overrides, as rows of member and model.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<SquadSummaryRow> ModelOverrides { get; private set; } = [];

    /// <summary>App text about config.json: absent, unreadable, refused, and its warnings. Empty when there is nothing to say.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> ConfigNotices { get; private set; } = [];

    /// <summary>
    /// The hosts the project is set up for (WB-057, FR-18), from <c>clients</c> in the project's own
    /// config.json (also for a linked team), each name escaped.
    /// </summary>
    [ObservableProperty]
    public partial string HostsText { get; private set; } = NotOpenedText;

    /// <summary>
    /// <see cref="SquadHosts.WarningText"/> when <c>clients</c> exists and leaves out Copilot, else
    /// null. Fixed app text: it never repeats a host name.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddCopilotCommand))]
    [NotifyPropertyChangedFor(nameof(AddCopilotCommandName))]
    public partial string? HostsWarning { get; private set; }

    /// <summary>The Squad command that adds Copilot, shown with <see cref="HostsWarning"/>; null without it.</summary>
    public string? AddCopilotCommand => HostsWarning is null ? null : SquadHosts.AddCopilotCommand;

    /// <summary>The screen reader's name for <see cref="AddCopilotCommand"/>: what it is, then the command.</summary>
    public string? AddCopilotCommandName => AddCopilotCommand is { } command ? "Command to add Copilot: " + command : null;

    /// <summary>Squad health (FR-16).</summary>
    public SquadHealthViewModel Health { get; } = new();

    /// <summary>Detection, for tests: it completes once the result has been posted to the UI thread.</summary>
    internal Task Detection => _detection ?? Task.CompletedTask;

    /// <summary>True once <see cref="Update"/> has started detection, for tests.</summary>
    internal bool DetectionStarted => _detection is not null;

    /// <summary>The roster, config and health reads, for tests: it completes once every result has been posted.</summary>
    internal Task Loading => _load ?? Task.CompletedTask;

    /// <summary>
    /// The root the document reads wait on, for tests. Every branch of the load settles it before
    /// the load completes, so a test can check it as soon as <see cref="Loading"/> has completed
    /// instead of waiting on a document that would never be released.
    /// </summary>
    internal Task<SquadRootResolution?> RootForDocuments => _root.Task;

    private IEnumerable<SquadDocumentViewModel> TeamDocuments => [Team, Decisions, Routing, Config];

    /// <summary>The first call starts deciding whether the session's folder is a Squad project; later calls do nothing.</summary>
    public void Update(SessionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        UiThread.Assert(_ui);
        _detection ??= DetectAsync(info.WorkingDirectory);
    }

    public void Dispose()
    {
        foreach (var document in TeamDocuments)
        {
            document.PropertyChanged -= OnDocumentChanged;
        }

        _root.TrySetResult(null);
        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    private SquadDocumentViewModel Document(string title, SquadDocumentRequest request) =>
        new(title, ct => ReadDocumentAsync(request, ct), _ui, _token);

    private async Task<SquadDocumentResult> ReadDocumentAsync(SquadDocumentRequest request, CancellationToken ct)
    {
        var resolution = await _root.Task.WaitAsync(ct).ConfigureAwait(false);
        if (resolution is SquadRootResolution.Linked { Followed: null } linked)
        {
            // Nothing outside the project may be read, and the project's own files are not the team's.
            return new SquadDocumentResult.LinkedTeam(linked.Explanation);
        }

        var root = ReadableRoot(resolution) ?? throw new InvalidOperationException("The squad directory was not resolved.");
        return await _documents.ReadAsync(root, request, ct).ConfigureAwait(false);
    }

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SquadDocumentViewModel.IsSelected) && sender is SquadDocumentViewModel { IsSelected: true } document && _load is not null)
        {
            document.EnsureLoaded();
        }
    }

    private void OpenMemberDocument(SquadMemberViewModel member, SquadDocumentKind kind)
    {
        UiThread.Assert(_ui);

        // No "not opened yet" check is needed here (risk 13): members exist only once LoadRosterAsync
        // has read the roster, and that runs only after StartLoad has set _load, which happens only
        // when the tab is opened. Before then Members is empty, so there is nothing to click.
        if (member.Id is not { } id)
        {
            return;
        }

        var request = kind == SquadDocumentKind.Charter ? SquadDocumentRequest.CharterOf(id) : SquadDocumentRequest.HistoryOf(id);
        var title = (kind == SquadDocumentKind.Charter ? "Charter of " : "History of ") + member.Name.Spoken;
        var document = Document(title, request);
        MemberDocument = document;
        document.EnsureLoaded();
    }

    private async Task DetectAsync(string workingDirectory)
    {
        var token = _token;
        ProjectInfo? project = null;
        try
        {
            var detection = await Task.Run(() => _detector.DetectAsync(new ProjectDetectionRequest(workingDirectory), token), token)
                .ConfigureAwait(false);
            project = detection.Project is { Kind: ProjectKind.Squad, SquadMarkerDirectory: not null } squad ? squad : null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            // A folder that cannot be checked is not offered a Squad tab: fail closed.
            project = null;
        }

        await PostAsync(() =>
        {
            _project = project;
            IsSquadProject = project is not null;
            if (IsOpen)
            {
                StartLoad();
            }
        }).ConfigureAwait(false);
    }

    private void StartLoad()
    {
        if (_load is not null || _project is not { } project)
        {
            return;
        }

        StatusText = null;
        RosterSource = ReadingRosterText;
        Health.ShowRunning();
        _load = LoadAsync(project, _token);
        foreach (var document in TeamDocuments.Where(document => document.IsSelected))
        {
            document.EnsureLoaded();
        }
    }

    /// <summary>
    /// The load path: the only place the root is resolved (risk 13). Runs once, after the tab has
    /// been opened for a Squad project.
    /// </summary>
    private async Task LoadAsync(ProjectInfo project, CancellationToken ct)
    {
        SquadRootResolution? resolution;
        try
        {
            resolution = await Task.Run(() => _resolver.ResolveAsync(project, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            resolution = null;
        }

        if (resolution is SquadRootResolution.Linked { Followed: null } linked)
        {
            // WB-055, SEC-08: the team lives outside the project and may not be read. Say why, and
            // read nothing: not the roster, the config or health of the project's own files.
            // The hosts are the project's own, not the team's, so they are still shown (#57 ruling).
            _root.TrySetResult(resolution);
            var explanation = ApprovalText.MakeVisible(linked.Explanation);
            var hostsOfLinked = Task.Run(() => _clients.ReadAsync(project, ct), ct);
            await PostAsync(() =>
            {
                StatusText = explanation;
                RosterSource = LinkedNotReadText;
                ConfigNotices = [LinkedNotReadText];
                Health.ShowNotRun(LinkedNotReadText);
            }).ConfigureAwait(false);
            await ShowHostsAsync(hostsOfLinked, ct).ConfigureAwait(false);
            return;
        }

        if (ReadableRoot(resolution) is not { } root)
        {
            // The resolver failed or gave no root it may read: fail closed.
            _root.TrySetResult(null);
            // The hosts are not read either, so "nothing was read" holds.
            await PostAsync(() =>
            {
                StatusText = RootUnreadableText;
                RosterSource = RosterFailedText;
                HostsText = HostsUnknownText;
                HostsWarning = null;
                Health.ShowFailed();
            }).ConfigureAwait(false);
            return;
        }

        _root.TrySetResult(resolution);

        // The project's own hosts, for a local and a followed team alike: never the followed root's.
        var hosts = Task.Run(() => _clients.ReadAsync(project, ct), ct);
        if (resolution is SquadRootResolution.Linked followed)
        {
            // A followed team: say that it is linked and why it is shown.
            var explanation = ApprovalText.MakeVisible(followed.Explanation);
            await PostAsync(() => StatusText = explanation).ConfigureAwait(false);
        }

        await Task.WhenAll(
            LoadRosterAsync(root, ct),
            LoadConfigAsync(root, ct),
            LoadHealthAsync(root, ct),
            ShowHostsAsync(hosts, ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows the result of the hosts read that <see cref="LoadAsync"/> started. Only a Read status
    /// shows hosts that can warn; Absent shows "Not set"; anything else, or an exception, shows the
    /// hosts as unknown and no warning (fail closed). This method calls no reader.
    /// </summary>
    private async Task ShowHostsAsync(Task<SquadClients> read, CancellationToken ct)
    {
        SquadClients? clients;
        try
        {
            clients = await read.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            clients = null;
        }

        await PostAsync(() =>
        {
            HostsText = clients switch
            {
                { Status: ConfigStatus.Read } => SquadHosts.Describe(clients.Clients),
                { Status: ConfigStatus.Absent } => SquadHosts.Describe(null),
                _ => HostsUnknownText,
            };
            HostsWarning = clients is { Status: ConfigStatus.Read } && SquadHosts.LacksCopilot(clients.Clients) ? SquadHosts.WarningText : null;
        }).ConfigureAwait(false);
    }

    /// <summary>The root to read for <paramref name="resolution"/>: the local root or the followed one; null when there is none.</summary>
    private static SquadRoot? ReadableRoot(SquadRootResolution? resolution) => resolution switch
    {
        SquadRootResolution.Local { Root: { Source: SquadRootSource.ProjectLocal } local } => local,
        SquadRootResolution.Linked { Followed: { Source: SquadRootSource.LinkedFollowed } followed } => followed,
        _ => null,
    };

    private async Task LoadRosterAsync(SquadRoot root, CancellationToken ct)
    {
        SquadRoster? roster;
        try
        {
            roster = await Task.Run(() => _roster.ReadAsync(root, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            roster = null;
        }

        var members = roster is null ? [] : roster.Members.Select(member => new SquadMemberViewModel(member, OpenMemberDocument)).ToList();
        var ids = (roster is null ? [] : roster.Members.Select(member => member.Id).OfType<string>())
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
        await PostAsync(() =>
        {
            RosterSource = roster is null ? RosterFailedText : SourceText(roster.Source);
            Members = members;
            RosterWarnings = roster is null ? [] : [.. roster.Warnings.Select(warning => ApprovalText.MakeVisible(warning.Message))];
            RosterChanged?.Invoke(ids);
        }).ConfigureAwait(false);
    }

    private async Task LoadConfigAsync(SquadRoot root, CancellationToken ct)
    {
        SquadConfig? config;
        try
        {
            config = await Task.Run(() => _config.ReadAsync(root, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            config = null;
        }

        await PostAsync(() =>
        {
            if (config is null)
            {
                ModelSummary = [];
                ModelOverrides = [];
                ConfigNotices = [ConfigFailedText];
                return;
            }

            ModelSummary = Summary(config);
            ModelOverrides = [.. config.AgentModelOverrides
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new SquadSummaryRow(ApprovalText.MakeVisible(pair.Key), ApprovalText.MakeVisible(pair.Value)))];
            ConfigNotices = [.. ConfigStatusText(config.Status), .. config.Warnings.Select(warning => ApprovalText.MakeVisible(warning.Message))];
        }).ConfigureAwait(false);
    }

    private async Task LoadHealthAsync(SquadRoot root, CancellationToken ct)
    {
        HealthResult? result;
        try
        {
            result = await Task.Run(() => _health.RunAsync(root.ProjectDirectory, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            result = null;
        }

        await PostAsync(() =>
        {
            if (result is null)
            {
                Health.ShowFailed();
            }
            else
            {
                Health.Show(result);
            }
        }).ConfigureAwait(false);
    }

    private Task PostAsync(Action apply)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            try
            {
                apply();
            }
            finally
            {
                done.SetResult();
            }
        });
        return done.Task;
    }

    internal static string SourceText(RosterSource source) => source switch
    {
        Core.SquadContext.RosterSource.CapabilitiesBlock => "Roster source: the Team Capabilities block in .github/agents/squad.agent.md.",
        Core.SquadContext.RosterSource.TeamMd => "Roster source: team.md in the squad directory (there is no complete Team Capabilities block).",
        _ => "No roster could be read.",
    };

    private static IEnumerable<string> ConfigStatusText(ConfigStatus status) => status switch
    {
        ConfigStatus.Absent => ["There is no config.json, so Squad's defaults apply."],
        ConfigStatus.Unreadable => ["config.json could not be read or parsed, so nothing in it is shown."],
        ConfigStatus.Refused => ["config.json was refused: it is outside the squad directory or not a regular file."],
        _ => [],
    };

    private static List<SquadSummaryRow> Summary(SquadConfig config) =>
    [
        new("Default model", config.DefaultModel is { } model ? ApprovalText.MakeVisible(model) : NotSet),
        new("Model profile", config.ModelProfile switch
        {
            ModelProfile.QualityFirst => "quality-first",
            ModelProfile.Balanced => "balanced",
            ModelProfile.Economy => "economy",
            ModelProfile.Hydrafusion => "hydrafusion",
            _ => NotSet,
        }),
        new("Cost ceiling", config.MaxCategory switch
        {
            CostCategory.Lightweight => "lightweight",
            CostCategory.Versatile => "versatile",
            CostCategory.Powerful => "powerful",
            _ => NotSet,
        }),
        new("Economy mode (legacy)", config.EconomyMode switch
        {
            true => "On",
            false => "Off",
            null => NotSet,
        }),
    ];
}

/// <summary>Creates the Squad tab for a session detail screen; the screen disposes it when it closes.</summary>
internal sealed class SquadTabViewModelFactory(
    IProjectDetector detector,
    ISquadRootResolver resolver,
    ISquadConfigReader config,
    ISquadClientsReader clients,
    ISquadRosterReader roster,
    ISquadDocumentProvider documents,
    ISquadHealthRunner health,
    IUiDispatcher ui)
{
    public SquadTabViewModel Create() => new(detector, resolver, config, clients, roster, documents, health, ui);
}

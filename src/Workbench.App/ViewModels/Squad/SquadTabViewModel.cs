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
/// <item><description>Nothing else is read until the tab is opened (<see cref="IsOpen"/>): then the
/// roster, the config and health. Each document is read the first time its own tab is
/// opened.</description></item>
/// <item><description>All file access is Core's (<see cref="ISquadRosterReader"/>,
/// <see cref="ISquadConfigReader"/>, <see cref="ISquadDocumentProvider"/>) under its confinement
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
    internal const string NotSet = "Not set";

    private readonly IProjectDetector _detector;
    private readonly ISquadConfigReader _config;
    private readonly ISquadRosterReader _roster;
    private readonly ISquadDocumentProvider _documents;
    private readonly ISquadHealthRunner _health;
    private readonly IUiDispatcher _ui;
    private readonly CancellationTokenSource _cancellation = new();
    private readonly CancellationToken _token;
    private readonly TaskCompletionSource<SquadRoot?> _root = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ProjectInfo? _project;
    private Task? _detection;
    private Task? _load;

    public SquadTabViewModel(
        IProjectDetector detector,
        ISquadConfigReader config,
        ISquadRosterReader roster,
        ISquadDocumentProvider documents,
        ISquadHealthRunner health,
        IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(detector);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(health);
        ArgumentNullException.ThrowIfNull(ui);
        _detector = detector;
        _config = config;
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

    /// <summary>App text about the tab as a whole: not opened, or the squad directory could not be resolved. Null otherwise.</summary>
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

    /// <summary>Squad health (FR-16).</summary>
    public SquadHealthViewModel Health { get; } = new();

    /// <summary>Detection, for tests: it completes once the result has been posted to the UI thread.</summary>
    internal Task Detection => _detection ?? Task.CompletedTask;

    /// <summary>True once <see cref="Update"/> has started detection, for tests.</summary>
    internal bool DetectionStarted => _detection is not null;

    /// <summary>The roster, config and health reads, for tests: it completes once every result has been posted.</summary>
    internal Task Loading => _load ?? Task.CompletedTask;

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
        var root = await _root.Task.WaitAsync(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The squad directory was not resolved.");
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

    private async Task LoadAsync(ProjectInfo project, CancellationToken ct)
    {
        SquadRoot root;
        try
        {
            root = await Task.Run(() => SquadRoot.ForLocalProject(project), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception)
        {
            _root.TrySetResult(null);
            await PostAsync(() =>
            {
                StatusText = RootUnreadableText;
                RosterSource = RosterFailedText;
                Health.ShowFailed();
            }).ConfigureAwait(false);
            return;
        }

        _root.TrySetResult(root);
        await Task.WhenAll(
            LoadRosterAsync(root, ct),
            LoadConfigAsync(root, ct),
            LoadHealthAsync(root, ct)).ConfigureAwait(false);
    }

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
        await PostAsync(() =>
        {
            RosterSource = roster is null ? RosterFailedText : SourceText(roster.Source);
            Members = members;
            RosterWarnings = roster is null ? [] : [.. roster.Warnings.Select(warning => ApprovalText.MakeVisible(warning.Message))];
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
    ISquadConfigReader config,
    ISquadRosterReader roster,
    ISquadDocumentProvider documents,
    ISquadHealthRunner health,
    IUiDispatcher ui)
{
    public SquadTabViewModel Create() => new(detector, config, roster, documents, health, ui);
}

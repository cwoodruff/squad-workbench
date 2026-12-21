using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.App.Threading;
using Workbench.App.ViewModels.Squad;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels;

/// <summary>
/// The New session screen (spec 2.11, FR-01, FR-02, WB-032): choose a folder, write a prompt and
/// start. The detected project kind and the agent and model that will be requested are shown before
/// starting. The folder is checked by Core's <see cref="IProjectDetector"/> off the UI thread
/// (#163); a newer folder cancels the check of an older one, and only the newest result is shown.
/// </summary>
/// <remarks>
/// WB-057 (FR-18): once the check reports a Squad project, the hosts in the project's own config are
/// read through <see cref="ISquadClientsReader"/> (health-free, decision 1b as amended for #57), off
/// the UI thread and cancelled with the folder. When <c>clients</c> exists and leaves out Copilot, a
/// warning and the Squad command that adds Copilot are shown. The read is not part of
/// <see cref="IsChecking"/> and Start never waits for it (risk 13); any failure shows no warning.
/// </remarks>
internal sealed partial class NewSessionViewModel : ObservableObject, IDisposable
{
    public const string AutomaticModelText = "Automatic (the runtime's default model)";

    /// <summary>Shown next to the Model field when the runtime cannot choose a model.</summary>
    public const string ModelNotSupportedText =
        "This runtime cannot choose a model, so the session uses the runtime's default model.";

    private readonly ISessionManager _manager;
    private readonly INavigator _navigator;
    private readonly IFolderPicker _picker;
    private readonly IProjectDetector _detector;
    private readonly ISquadClientsReader _clients;
    private readonly IRecentFolders _recent;
    private readonly IUiDispatcher _ui;
    private readonly CancellationTokenSource _cancellation = new();

    /// <summary>The check in progress, or null. Owned by the check: it disposes it when done.</summary>
    private CancellationTokenSource? _detection;

    /// <summary>The hosts read in progress, or null. Owned by the read: it disposes it when done.</summary>
    private CancellationTokenSource? _hosts;

    private FolderState _state = FolderState.None;
    private ProjectDetection? _detected;

    public NewSessionViewModel(
        ISessionManager manager,
        INavigator navigator,
        IFolderPicker picker,
        IProjectDetector detector,
        ISquadClientsReader clients,
        IRecentFolders recent,
        IUiDispatcher ui,
        RuntimeCapabilities capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(clients);
        _manager = manager;
        _navigator = navigator;
        _picker = picker;
        _detector = detector;
        _clients = clients;
        _recent = recent;
        _ui = ui;
        UiThread.Assert(_ui);
        CanChooseModel = capabilities.ModelSelection;
        RecentFolders = _recent.Load();
        Describe();
    }

    private enum FolderState
    {
        None,
        Checking,
        Found,
        Missing,
        NotFullPath,
        Unreadable,
    }

    public string Title { get; } = "New session";

    /// <summary>Folders used before, newest first.</summary>
    public IReadOnlyList<string> RecentFolders { get; }

    public bool HasRecentFolders => RecentFolders.Count > 0;

    /// <summary>The folder the session runs in.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Folder { get; set; } = "";

    /// <summary>The first prompt; may span lines.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial string Prompt { get; set; } = "";

    /// <summary>The agent to ask for. Empty means automatic.</summary>
    [ObservableProperty]
    public partial string Agent { get; set; } = "";

    /// <summary>
    /// The model to ask for. Empty means automatic. Used only when <see cref="CanChooseModel"/> is
    /// true: the session manager refuses a model the runtime cannot choose.
    /// </summary>
    [ObservableProperty]
    public partial string Model { get; set; } = "";

    /// <summary>
    /// Whether the runtime can choose a model (<see cref="RuntimeCapabilities.ModelSelection"/>).
    /// When false the Model field is read-only and <see cref="ModelText"/> says why.
    /// </summary>
    public bool CanChooseModel { get; }

    /// <summary>The Model field is read-only when the runtime cannot choose a model.</summary>
    public bool IsModelReadOnly => !CanChooseModel;

    /// <summary>A recent folder picked from the list; choosing one fills <see cref="Folder"/>.</summary>
    [ObservableProperty]
    public partial string? SelectedRecentFolder { get; set; }

    /// <summary>The detected project kind, shown before starting.</summary>
    [ObservableProperty]
    public partial string ProjectText { get; private set; } = "";

    /// <summary>Which agent the session will request.</summary>
    [ObservableProperty]
    public partial string AgentText { get; private set; } = "";

    /// <summary>Which model the session will request, or why none can be chosen.</summary>
    [ObservableProperty]
    public partial string ModelText { get; private set; } = "";

    /// <summary>What the project check ignored (for example a damaged project file), or null.</summary>
    [ObservableProperty]
    public partial string? WarningText { get; private set; }

    /// <summary>
    /// <see cref="SquadHosts.WarningText"/> when the project's <c>clients</c> exists and leaves out
    /// Copilot, else null. Fixed app text that never repeats a host name (SEC-10). It never blocks Start.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddCopilotCommand))]
    [NotifyPropertyChangedFor(nameof(AddCopilotCommandName))]
    public partial string? HostsWarning { get; private set; }

    /// <summary>The Squad command that adds Copilot, shown with <see cref="HostsWarning"/>; null without it.</summary>
    public string? AddCopilotCommand => HostsWarning is null ? null : SquadHosts.AddCopilotCommand;

    /// <summary>The screen reader's name for <see cref="AddCopilotCommand"/>: what it is, then the command.</summary>
    public string? AddCopilotCommandName => AddCopilotCommand is { } command ? "Command to add Copilot: " + command : null;

    /// <summary>
    /// How many hosts reads have ended, by any path (shown, dropped as stale, cancelled or failed).
    /// Read on the UI thread; tests wait on it instead of sleeping.
    /// </summary>
    internal int FinishedHostReads { get; private set; }

    /// <summary>True once a hosts read has been started for the current folder, for tests.</summary>
    internal bool HostsReadStarted { get; private set; }

    /// <summary>True while the folder is being checked. Start waits for the check.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsChecking { get; private set; }

    /// <summary>Why the last start failed, or null.</summary>
    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsStarting { get; private set; }

    public void Dispose()
    {
        // Cancels the check and the hosts read in progress too: their tokens are linked to this one.
        _detection = null;
        _hosts = null;
        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    partial void OnFolderChanged(string value) => Describe();

    partial void OnAgentChanged(string value) => Render();

    partial void OnModelChanged(string value) => Render();

    partial void OnSelectedRecentFolderChanged(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Folder = value;
        }
    }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        var chosen = await _picker.PickFolderAsync();
        if (!string.IsNullOrEmpty(chosen))
        {
            Folder = chosen;
        }
    }

    [RelayCommand]
    private void Cancel() => _navigator.Show(AppPage.Sessions);

    private bool CanStart() =>
        !IsStarting && !IsChecking && _state == FolderState.Found && !string.IsNullOrWhiteSpace(Prompt);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var folder = Folder.Trim();
        ErrorText = null;
        StartSessionRequest request;
        try
        {
            request = new StartSessionRequest
            {
                WorkingDirectory = folder,
                Prompt = Prompt,
                Agent = RequestedAgent(),
                Model = RequestedModel(),
            };
        }
        catch (ArgumentException)
        {
            ErrorText = "That agent or model name cannot be used. Use letters, digits, dots, dashes and underscores only.";
            return;
        }

        IsStarting = true;
        try
        {
            var info = await _manager.StartAsync(request, _cancellation.Token);
            _recent.Add(folder);
            _navigator.ShowSessionDetail(info.Id);
        }
        catch (SessionLimitExceededException exception)
        {
            ErrorText = exception.Message;
        }
        catch (RuntimeStartException exception)
        {
            ErrorText = exception.Message;
        }
        catch (NotSupportedException exception)
        {
            ErrorText = exception.Message;
        }
        catch (ArgumentException)
        {
            ErrorText = "That folder or prompt cannot be used to start a session. Check that the folder exists.";
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsStarting = false;
        }
    }

    private string? RequestedAgent()
    {
        var explicitAgent = Agent.Trim();
        return explicitAgent.Length > 0 ? explicitAgent : _detected?.Selection.Agent;
    }

    /// <summary>The model to request: never one the runtime cannot choose.</summary>
    private string? RequestedModel()
    {
        if (!CanChooseModel)
        {
            return null;
        }

        var explicitModel = Model.Trim();
        return explicitModel.Length > 0 ? explicitModel : _detected?.Selection.Model;
    }

    /// <summary>Starts checking the current folder, cancelling any older check.</summary>
    private void Describe()
    {
        UiThread.Assert(_ui);
        _detection?.Cancel();
        _detection = null;
        _detected = null;
        _hosts?.Cancel();
        _hosts = null;
        HostsReadStarted = false;
        HostsWarning = null;

        var folder = Folder.Trim();
        if (folder.Length == 0)
        {
            SetState(FolderState.None);
            return;
        }

        if (!Path.IsPathFullyQualified(folder))
        {
            // The detector refuses a relative folder: it would resolve against the current directory (SEC-14).
            SetState(FolderState.NotFullPath);
            return;
        }

        var check = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
        _detection = check;
        SetState(FolderState.Checking);
        _ = DetectAsync(folder, check);
    }

    private async Task DetectAsync(string folder, CancellationTokenSource check)
    {
        try
        {
            var token = check.Token;
            ProjectDetection? detection = null;
            var state = FolderState.Found;
            try
            {
                // The detector walks the file system; keep that off the UI thread.
                detection = await Task.Run(() => _detector.DetectAsync(new ProjectDetectionRequest(folder), token), token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (DirectoryNotFoundException)
            {
                state = FolderState.Missing;
            }
            catch (ArgumentException)
            {
                state = FolderState.NotFullPath;
            }
            catch (Exception)
            {
                // IO and permission errors, and anything unexpected (including a cancellation that is
                // not this check's own), fail closed: the folder could not be read and Start stays
                // disabled. An exception must never leave the screen stuck on "Checking the folder…".
                state = FolderState.Unreadable;
            }

            // Back on the UI thread. A newer folder (or closing the screen) replaced this check.
            UiThread.Assert(_ui);
            if (!ReferenceEquals(_detection, check))
            {
                return;
            }

            _detection = null;
            _detected = detection;
            SetState(state);
            if (state == FolderState.Found && detection?.Project is { Kind: ProjectKind.Squad, SquadMarkerDirectory: not null } squad)
            {
                StartHostsRead(squad);
            }
        }
        finally
        {
            // Never leave _detection pointing at a disposed source: the next folder change cancels it.
            if (ReferenceEquals(_detection, check))
            {
                _detection = null;
            }

            check.Dispose();
            FinishedChecks++;
        }
    }

    /// <summary>
    /// Starts reading the hosts of <paramref name="project"/>, the current folder's Squad project.
    /// The read is cancelled with the folder (see <see cref="Describe"/>) and never awaited by Start.
    /// </summary>
    private void StartHostsRead(ProjectInfo project)
    {
        var read = CancellationTokenSource.CreateLinkedTokenSource(_cancellation.Token);
        _hosts = read;
        HostsReadStarted = true;
        _ = ReadHostsAsync(project, read);
    }

    private async Task ReadHostsAsync(ProjectInfo project, CancellationTokenSource read)
    {
        try
        {
            var token = read.Token;
            SquadClients? clients;
            try
            {
                // The reader opens a file; keep that off the UI thread.
                clients = await Task.Run(() => _clients.ReadAsync(project, token), token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // Any failure shows no warning: the hosts are a hint, never a reason to stop.
                clients = null;
            }

            // Back on the UI thread. A newer folder (or closing the screen) replaced this read.
            UiThread.Assert(_ui);
            if (!ReferenceEquals(_hosts, read))
            {
                return;
            }

            _hosts = null;
            HostsWarning = clients is { Status: ConfigStatus.Read } && SquadHosts.LacksCopilot(clients.Clients)
                ? SquadHosts.WarningText
                : null;
        }
        finally
        {
            if (ReferenceEquals(_hosts, read))
            {
                _hosts = null;
            }

            read.Dispose();
            FinishedHostReads++;
        }
    }

    /// <summary>
    /// How many folder checks have ended, by any path (a result shown, a stale result dropped, a
    /// cancellation or a failure). Read on the UI thread; tests wait on it instead of sleeping.
    /// </summary>
    internal int FinishedChecks { get; private set; }

    private void SetState(FolderState state)
    {
        _state = state;
        IsChecking = state == FolderState.Checking;
        Render();
    }

    private void Render()
    {
        var project = _detected?.Project;
        ProjectText = _state switch
        {
            FolderState.None => "Choose a folder to see what kind of project it is.",
            FolderState.Checking => "Checking the folder…",
            FolderState.Missing => "That folder does not exist.",
            FolderState.NotFullPath => "Enter the folder's full path.",
            FolderState.Unreadable => "That folder could not be read.",
            _ when project is { Kind: ProjectKind.Squad } => "Squad project: this folder has a Squad team.",
            _ when project is { RepositoryRoot: not null } => "Plain git project: no Squad team found.",
            _ => "Plain folder: no Squad team found.",
        };

        var selection = _detected?.Selection;
        WarningText = selection is { Warnings.Count: > 0 }
            ? string.Join(Environment.NewLine, selection.Warnings.Select(warning => warning.Message))
            : null;

        var explicitAgent = Agent.Trim().Length > 0;
        var agent = RequestedAgent();
        AgentText = agent is null
            ? "Agent: automatic (the runtime's default agent)."
            : explicitAgent
                ? $"Agent: the session will request '{agent}'."
                : selection?.AgentSource switch
                {
                    SelectionSource.SquadDetected => $"Agent: the session will request the '{agent}' agent.",
                    SelectionSource.ProjectFile => $"Agent: the session will request '{agent}', set by the project's .squad-workbench.json.",
                    _ => $"Agent: the session will request '{agent}'.",
                };

        ModelText = DescribeModel(selection);

        StartCommand.NotifyCanExecuteChanged();
    }

    private string DescribeModel(AgentSelection? selection)
    {
        if (!CanChooseModel)
        {
            return selection is { ModelSource: SelectionSource.ProjectFile }
                ? ModelNotSupportedText + " The model set by the project's .squad-workbench.json is not used."
                : ModelNotSupportedText;
        }

        var model = RequestedModel();
        if (model is null)
        {
            return "Model: " + AutomaticModelText.ToLowerInvariant() + ".";
        }

        return Model.Trim().Length == 0 && selection is { ModelSource: SelectionSource.ProjectFile }
            ? $"Model: the session will request '{model}', set by the project's .squad-workbench.json."
            : $"Model: the session will request '{model}'.";
    }
}

/// <summary>Creates a New session screen; the main window disposes it when the screen closes.</summary>
internal sealed class NewSessionViewModelFactory(
    ISessionManager manager,
    INavigator navigator,
    IFolderPicker picker,
    IProjectDetector detector,
    ISquadClientsReader clients,
    IRecentFolders recent,
    IUiDispatcher ui,
    RuntimeCapabilities capabilities)
{
    public NewSessionViewModel Create() => new(manager, navigator, picker, detector, clients, recent, ui, capabilities);
}

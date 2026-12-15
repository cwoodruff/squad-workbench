using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.App.ViewModels;

/// <summary>
/// The New session screen (spec 2.11, FR-01, FR-02, WB-032): choose a folder, write a prompt and
/// start. The detected project kind and the agent that will be requested are shown before starting.
/// </summary>
internal sealed partial class NewSessionViewModel : ObservableObject, IDisposable
{
    public const string AutomaticModelText = "Automatic (the runtime's default model)";

    private readonly ISessionManager _manager;
    private readonly INavigator _navigator;
    private readonly IFolderPicker _picker;
    private readonly IProjectInspector _inspector;
    private readonly IRecentFolders _recent;
    private readonly CancellationTokenSource _cancellation = new();
    private ProjectSummary? _project;

    public NewSessionViewModel(
        ISessionManager manager,
        INavigator navigator,
        IFolderPicker picker,
        IProjectInspector inspector,
        IRecentFolders recent)
    {
        _manager = manager;
        _navigator = navigator;
        _picker = picker;
        _inspector = inspector;
        _recent = recent;
        RecentFolders = _recent.Load();
        Describe();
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

    /// <summary>A recent folder picked from the list; choosing one fills <see cref="Folder"/>.</summary>
    [ObservableProperty]
    public partial string? SelectedRecentFolder { get; set; }

    /// <summary>The detected project kind, shown before starting.</summary>
    [ObservableProperty]
    public partial string ProjectText { get; private set; } = "";

    /// <summary>Which agent the session will request.</summary>
    [ObservableProperty]
    public partial string AgentText { get; private set; } = "";

    /// <summary>The model. Selecting a model is not supported yet, so this only says what happens.</summary>
    public string ModelText { get; } = AutomaticModelText;

    /// <summary>Why the last start failed, or null.</summary>
    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsStarting { get; private set; }

    public void Dispose()
    {
        _cancellation.Cancel();
        _cancellation.Dispose();
    }

    partial void OnFolderChanged(string value) => Describe();

    partial void OnAgentChanged(string value) => Describe();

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
        !IsStarting && _project is { Exists: true } && !string.IsNullOrWhiteSpace(Prompt);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        var folder = Folder.Trim();
        var request = new StartSessionRequest
        {
            WorkingDirectory = folder,
            Prompt = Prompt,
            Agent = RequestedAgent(),
        };

        ErrorText = null;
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
        return explicitAgent.Length > 0 ? explicitAgent : _project?.RequestedAgent;
    }

    private void Describe()
    {
        var folder = Folder.Trim();
        _project = folder.Length == 0 ? null : _inspector.Inspect(folder);

        ProjectText = _project switch
        {
            null => "Choose a folder to see what kind of project it is.",
            { Exists: false } => "That folder does not exist.",
            { IsSquadProject: true } => "Squad project: this folder has a Squad team.",
            { IsGitRepository: true } => "Plain git project: no Squad team found.",
            _ => "Plain folder: no Squad team found.",
        };

        var requested = RequestedAgent();
        AgentText = requested is null
            ? "Agent: automatic (the runtime's default agent)."
            : _project is { IsSquadProject: true } && Agent.Trim().Length == 0
                ? $"Agent: the session will request the '{requested}' agent."
                : $"Agent: the session will request '{requested}'.";

        StartCommand.NotifyCanExecuteChanged();
    }
}

/// <summary>Creates a New session screen; the main window disposes it when the screen closes.</summary>
internal sealed class NewSessionViewModelFactory(
    ISessionManager manager,
    INavigator navigator,
    IFolderPicker picker,
    IProjectInspector inspector,
    IRecentFolders recent)
{
    public NewSessionViewModel Create() => new(manager, navigator, picker, inspector, recent);
}

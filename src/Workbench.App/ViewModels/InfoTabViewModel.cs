using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.App.ViewModels;

/// <summary>One line of the runtime's capability list on the Info tab.</summary>
/// <param name="Name">What the capability is, in words.</param>
/// <param name="Value">Whether the runtime has it, in words.</param>
internal sealed record CapabilityRow(string Name, string Value);

/// <summary>
/// The Info tab of the session detail screen (WB-059, FR-20): where the session runs and as what.
/// The working directory, the requested and effective agent, the model, the start time, the runtime
/// and its capabilities, the journal file with an open-folder action, and the git context read by
/// <see cref="IGitContextReader"/> (which never runs git).
/// </summary>
/// <remarks>
/// Every string that comes from the session, the runtime or the repository is passed through the
/// SEC-10 escaper (<see cref="ApprovalText.MakeVisible"/>) and shown as plain text, never markup.
/// The git context is read once, off the UI thread, the first time the session is known; call
/// members on the UI thread only.
/// </remarks>
internal sealed partial class InfoTabViewModel : ObservableObject
{
    internal const string NotARepositoryText = "This folder is not in a git repository.";
    internal const string ReadingGitText = "Reading the git context…";
    internal const string NotKnownYet = "Not known yet";
    internal const string JournalFolderMissingPrefix = "The journal folder does not exist yet: ";
    internal const string JournalFolderNotOpenedPrefix = "The system did not open the journal folder: ";

    private readonly IGitContextReader _git;
    private readonly IFolderLauncher _launcher;
    private readonly ErrorSurface _errors;
    private readonly IUiDispatcher _ui;
    private readonly SessionRuntimeDescription _runtime;
    private string? _journalPath;
    private Task? _gitLoad;

    public InfoTabViewModel(IGitContextReader git, SessionRuntimeDescription runtime, IFolderLauncher launcher, ErrorSurface errors, IUiDispatcher ui)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(ui);

        _git = git;
        _runtime = runtime;
        _launcher = launcher;
        _errors = errors;
        _ui = ui;
        RuntimeName = ApprovalText.MakeVisible(runtime.Name);
        Capabilities = DescribeCapabilities(runtime.Capabilities);
    }

    /// <summary>The runtime every session runs on.</summary>
    public string RuntimeName { get; }

    /// <summary>What the runtime can do, one line per capability.</summary>
    public IReadOnlyList<CapabilityRow> Capabilities { get; }

    [ObservableProperty]
    public partial string WorkingDirectory { get; private set; } = NotKnownYet;

    [ObservableProperty]
    public partial string RequestedAgent { get; private set; } = NotKnownYet;

    [ObservableProperty]
    public partial string EffectiveAgent { get; private set; } = NotKnownYet;

    [ObservableProperty]
    public partial string Model { get; private set; } = NotKnownYet;

    [ObservableProperty]
    public partial string StartedAt { get; private set; } = NotKnownYet;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenJournalFolderCommand))]
    public partial string JournalPath { get; private set; } = NotKnownYet;

    /// <summary>True until the git context has been read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GitStatusText))]
    public partial bool IsReadingGit { get; private set; } = true;

    /// <summary>True when the folder is in a repository; the repository rows are shown only then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GitStatusText))]
    public partial bool IsRepository { get; private set; }

    /// <summary>"Reading", or the plain "not a repository" statement; null when the repository rows say it all.</summary>
    public string? GitStatusText => IsReadingGit ? ReadingGitText : IsRepository ? null : NotARepositoryText;

    [ObservableProperty]
    public partial string? Repository { get; private set; }

    /// <summary>The worktree's own folder when the session runs in a linked worktree; null otherwise.</summary>
    [ObservableProperty]
    public partial string? Worktree { get; private set; }

    [ObservableProperty]
    public partial string? Branch { get; private set; }

    [ObservableProperty]
    public partial string? Remote { get; private set; }

    /// <summary>Why part of the git context is missing, or null.</summary>
    [ObservableProperty]
    public partial string? GitProblem { get; private set; }

    /// <summary>The git read started by the first <see cref="Update"/>, for tests: it completes once the result is posted to the UI thread.</summary>
    internal Task GitLoad => _gitLoad ?? Task.CompletedTask;

    /// <summary>Shows <paramref name="info"/>. The first call also starts reading the git context of its working directory.</summary>
    public void Update(SessionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        UiThread.Assert(_ui);

        WorkingDirectory = ApprovalText.MakeVisible(info.WorkingDirectory);
        RequestedAgent = info.Agent is null ? NotKnownYet : Name(info.Agent.Requested, "None (the runtime's default)");
        EffectiveAgent = info.Agent is null ? NotKnownYet : Name(info.Agent.Effective, "Not reported by the runtime");
        Model = info.Model is { } model
            ? ApprovalText.MakeVisible(model)
            : _runtime.Capabilities.ModelSelection
                ? "The runtime's default"
                : "The runtime's default (this runtime does not support choosing a model)";
        StartedAt = info.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
        _journalPath = info.JournalPath;
        JournalPath = info.JournalPath is { } journal ? ApprovalText.MakeVisible(journal) : "Not known";

        _gitLoad ??= LoadGitAsync(info.WorkingDirectory);
    }

    private bool CanOpenJournalFolder() => _journalPath is not null;

    [RelayCommand(CanExecute = nameof(CanOpenJournalFolder))]
    private async Task OpenJournalFolderAsync()
    {
        var folder = _journalPath is null ? null : Path.GetDirectoryName(_journalPath);
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
        {
            _errors.Inform(JournalFolderMissingPrefix + ApprovalText.MakeVisible(directory.FullName));
            return;
        }

        if (!await _launcher.LaunchAsync(directory).ConfigureAwait(true))
        {
            _errors.Report(JournalFolderNotOpenedPrefix + ApprovalText.MakeVisible(directory.FullName));
        }
    }

    private async Task LoadGitAsync(string workingDirectory)
    {
        GitContext? context;
        string? failure = null;
        try
        {
            context = await Task.Run(() => _git.Read(workingDirectory)).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            context = null;
            failure = "The git context could not be read.";
        }

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            ApplyGit(context, failure);
            done.SetResult();
        });
        await done.Task.ConfigureAwait(false);
    }

    private void ApplyGit(GitContext? context, string? failure)
    {
        IsReadingGit = false;
        IsRepository = context is not null;
        GitProblem = failure ?? (context?.Problem is { } problem ? ApprovalText.MakeVisible(problem) : null);
        if (context is null)
        {
            Repository = Worktree = Branch = Remote = null;
            return;
        }

        Repository = ApprovalText.MakeVisible(context.RepositoryRoot);
        Worktree = context.IsLinkedWorktree ? ApprovalText.MakeVisible(context.WorktreeRoot) : null;
        Branch = context.Branch is { } branch ? ApprovalText.MakeVisible(branch)
            : context.DetachedAt is { } commit ? $"Detached at {ApprovalText.MakeVisible(commit)}"
            : "Unknown";
        Remote = context.RemoteUrl is { } url
            ? $"{ApprovalText.MakeVisible(context.RemoteName ?? "remote")}: {ApprovalText.MakeVisible(url)}"
            : "None";
    }

    private static string Name(string? name, string whenNull) => name is null ? whenNull : ApprovalText.MakeVisible(name);

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private static List<CapabilityRow> DescribeCapabilities(RuntimeCapabilities capabilities)
    {
        var kinds = capabilities.VerifiedPermissionKinds.Count == 0
            ? "None"
            : string.Join(", ", capabilities.VerifiedPermissionKinds.Select(kind => kind.ToString()).Order(StringComparer.Ordinal));
        return
        [
            new("Approvals", YesNo(capabilities.Approvals)),
            new("Verified approval kinds", kinds),
            new("Literal command shown", YesNo(capabilities.LiteralCommand)),
            new("Paths resolved by the runtime", YesNo(capabilities.ResolvedPaths)),
            new("Runtime cancels abandoned requests", YesNo(capabilities.HandlerCancellation)),
            new("Input while a turn runs", YesNo(capabilities.Steering)),
            new("Model choice", YesNo(capabilities.ModelSelection)),
            new("Mode choice", YesNo(capabilities.ModeSelection)),
            new("Team member attribution", capabilities.MemberAttribution switch
            {
                MemberAttribution.Full => "Full",
                MemberAttribution.Partial => "Partial: the dispatch is reliable, the member name is reported by the agent",
                _ => "None",
            }),
            new("Process ids", YesNo(capabilities.ProcessIds)),
        ];
    }
}

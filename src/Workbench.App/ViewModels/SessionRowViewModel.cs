using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Workbench.App.Sessions;
using Workbench.Core.Sessions;

namespace Workbench.App.ViewModels;

/// <summary>Which of the Sessions page's three groups a session belongs in (spec 2.11).</summary>
internal enum SessionGroup
{
    NeedsYou,
    Running,
    Finished,
}

/// <summary>One row of the Sessions page: project, prompt summary, status, what it waits for and elapsed time.</summary>
internal sealed partial class SessionRowViewModel : ObservableObject
{
    public SessionRowViewModel(SessionInfo info, DateTimeOffset now, Action<SessionId> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        Id = info.Id;
        OpenCommand = new RelayCommand(() => open(Id));
        Info = info;
        Refresh(info, now);
    }

    public SessionId Id { get; }

    public SessionInfo Info { get; private set; }

    /// <summary>Opens the session's detail.</summary>
    public IRelayCommand OpenCommand { get; }

    [ObservableProperty]
    public partial string Project { get; private set; } = "";

    /// <summary>The working directory in full, for the tooltip.</summary>
    [ObservableProperty]
    public partial string Folder { get; private set; } = "";

    [ObservableProperty]
    public partial string PromptSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string StatusText { get; private set; } = "";

    /// <summary>What the session waits for, or null.</summary>
    [ObservableProperty]
    public partial string? WaitingText { get; private set; }

    [ObservableProperty]
    public partial string Elapsed { get; private set; } = "";

    /// <summary>What a screen reader says for the row.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = "";

    public SessionGroup Group => GroupOf(Info);

    public static SessionGroup GroupOf(SessionInfo info) =>
        SessionText.IsFinished(info.Status) ? SessionGroup.Finished
        : info.NeedsYou ? SessionGroup.NeedsYou
        : SessionGroup.Running;

    /// <summary>Takes a newer view of the session.</summary>
    public void Update(SessionInfo info, DateTimeOffset now)
    {
        Info = info;
        Refresh(info, now);
        OnPropertyChanged(nameof(Group));
    }

    /// <summary>Recomputes the elapsed time.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (Info.EndedAt is null)
        {
            Elapsed = SessionText.Elapsed(Info, now);
            AccessibleName = Name();
        }
    }

    private void Refresh(SessionInfo info, DateTimeOffset now)
    {
        Project = SessionText.Project(info.WorkingDirectory);
        Folder = info.WorkingDirectory;
        PromptSummary = SessionText.PromptSummary(info.Prompt);
        StatusText = SessionText.Status(info.Status);
        WaitingText = SessionText.Waiting(info);
        Elapsed = SessionText.Elapsed(info, now);
        AccessibleName = Name();
    }

    private string Name() =>
        $"{Project}: {PromptSummary}. {StatusText}.{(WaitingText is null ? "" : " " + WaitingText + ".")} {Elapsed}.";
}

using Workbench.Core.Sessions;

namespace Workbench.App.Services;

/// <inheritdoc cref="INavigator"/>
internal sealed class Navigator : INavigator
{
    public AppPage Current { get; private set; } = AppPage.Sessions;

    public SessionId? CurrentSession { get; private set; }

    public bool IsNewSession { get; private set; }

    public event EventHandler? CurrentChanged;

    public void Show(AppPage page)
    {
        if (!Enum.IsDefined(page))
        {
            throw new ArgumentOutOfRangeException(nameof(page), page, "Unknown page.");
        }

        if (page == Current && CurrentSession is null && !IsNewSession)
        {
            return;
        }

        Current = page;
        CurrentSession = null;
        IsNewSession = false;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ShowSessionDetail(SessionId id)
    {
        if (!id.IsValid)
        {
            throw new ArgumentException("A session needs a valid id.", nameof(id));
        }

        if (CurrentSession == id)
        {
            return;
        }

        Current = AppPage.Sessions;
        CurrentSession = id;
        IsNewSession = false;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ShowNewSession()
    {
        if (IsNewSession)
        {
            return;
        }

        Current = AppPage.Sessions;
        CurrentSession = null;
        IsNewSession = true;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }
}

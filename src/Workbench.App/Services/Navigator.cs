namespace Workbench.App.Services;

/// <inheritdoc cref="INavigator"/>
internal sealed class Navigator : INavigator
{
    public AppPage Current { get; private set; } = AppPage.Sessions;

    public event EventHandler? CurrentChanged;

    public void Show(AppPage page)
    {
        if (!Enum.IsDefined(page))
        {
            throw new ArgumentOutOfRangeException(nameof(page), page, "Unknown page.");
        }

        if (page == Current)
        {
            return;
        }

        Current = page;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
    }
}

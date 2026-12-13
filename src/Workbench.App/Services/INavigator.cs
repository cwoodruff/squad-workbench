namespace Workbench.App.Services;

/// <summary>
/// Moves the main window between its pages. View models navigate through this and never create
/// views. WB-031 and WB-033 add <c>ShowSessionDetail(SessionId)</c> once WB-019 has defined
/// <c>SessionId</c> (M1 design review).
/// </summary>
internal interface INavigator
{
    /// <summary>The page shown now.</summary>
    public AppPage Current { get; }

    /// <summary>Raised after <see cref="Current"/> changes, on the thread that called <see cref="Show"/>.</summary>
    public event EventHandler? CurrentChanged;

    /// <summary>Shows <paramref name="page"/>. Showing the current page again does nothing.</summary>
    public void Show(AppPage page);
}

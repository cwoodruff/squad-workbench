using Workbench.Core.Sessions;

namespace Workbench.App.Services;

/// <summary>
/// Moves the main window between its pages and the session detail screen (WB-031). View models
/// navigate through this and never create views.
/// </summary>
internal interface INavigator
{
    /// <summary>The page shown now. While a session detail is open it is <see cref="AppPage.Sessions"/>.</summary>
    public AppPage Current { get; }

    /// <summary>The session whose detail is open, or null when a page is shown.</summary>
    public SessionId? CurrentSession { get; }

    /// <summary>True while the New session screen is open (WB-032), over the Sessions page.</summary>
    public bool IsNewSession { get; }

    /// <summary>Raised after <see cref="Current"/> or <see cref="CurrentSession"/> changes, on the thread that called the navigator.</summary>
    public event EventHandler? CurrentChanged;

    /// <summary>Shows <paramref name="page"/>, closing any open session detail. Showing the current page again does nothing.</summary>
    public void Show(AppPage page);

    /// <summary>Opens the detail of <paramref name="id"/> over the Sessions page. Opening the one already open does nothing.</summary>
    public void ShowSessionDetail(SessionId id);

    /// <summary>Opens the New session screen over the Sessions page. Opening it again does nothing.</summary>
    public void ShowNewSession();
}

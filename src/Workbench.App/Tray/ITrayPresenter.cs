namespace Workbench.App.Tray;

/// <summary>What the tray menu does. Each runs on the UI thread.</summary>
/// <param name="Open">Shows or focuses the main window.</param>
/// <param name="NeedsYou">Shows the main window on the Needs you page.</param>
/// <param name="Quit">Starts the quit flow.</param>
internal sealed record TrayMenuActions(Action Open, Action NeedsYou, Action Quit);

/// <summary>
/// The operating system's tray icon (WB-041, FR-10), behind an interface so the state logic is
/// tested without one. Call it on the UI thread.
/// </summary>
internal interface ITrayPresenter : IDisposable
{
    /// <summary>
    /// Creates the icon and its menu. Returns true only when the icon exists and can be relied on
    /// to be reachable by the user; false (never an exception) when it cannot be created or its
    /// presence cannot be known.
    /// </summary>
    public bool TryCreate(TrayMenuActions actions, TrayStatus initial);

    /// <summary>Shows <paramref name="status"/>: the icon, the tooltip and the menu text.</summary>
    public void Update(TrayStatus status);
}

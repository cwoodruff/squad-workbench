namespace Workbench.App.Services;

/// <summary>The few things the tray, the window and the quit flow need from the application lifetime.</summary>
internal interface IAppShell
{
    /// <summary>Shows the main window if hidden, restores it if minimized, and brings it to the front.</summary>
    public void ShowMainWindow();

    /// <summary>Hides the main window; the process and its sessions keep running (FR-11).</summary>
    public void HideMainWindow();

    /// <summary>Asks the lifetime to exit, which stops the host and then the app (see <c>ShutdownCoordinator</c>).</summary>
    public void Exit();
}

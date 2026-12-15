namespace Workbench.App.Services;

/// <summary>The few things the tray and the window need from the application lifetime (WB-041).</summary>
internal interface IAppShell
{
    /// <summary>Shows the main window if hidden, restores it if minimized, and brings it to the front.</summary>
    public void ShowMainWindow();

    /// <summary>Starts the quit flow, the same path a shutdown request from the system takes.</summary>
    public void RequestQuit();
}

using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace Workbench.App.Services;

/// <summary>
/// <see cref="IAppShell"/> over the main window and the desktop lifetime. <see cref="Desktop"/> is
/// set by <c>App</c> once the lifetime exists. Use it on the UI thread.
/// </summary>
internal sealed class AppShell(MainWindowHolder window) : IAppShell
{
    /// <summary>The desktop lifetime, or null before the app has one.</summary>
    public IClassicDesktopStyleApplicationLifetime? Desktop { get; set; }

    public void ShowMainWindow()
    {
        if (window.Current is not Window main)
        {
            return;
        }

        if (!main.IsVisible)
        {
            main.Show();
        }

        if (main.WindowState == WindowState.Minimized)
        {
            main.WindowState = WindowState.Normal;
        }

        main.Activate();
    }

    public void HideMainWindow()
    {
        if (window.Current is Window main)
        {
            main.Hide();
        }
    }

    public void Exit() => Desktop?.TryShutdown();
}

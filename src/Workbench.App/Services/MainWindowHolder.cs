using Avalonia.Controls;

namespace Workbench.App.Services;

/// <summary>
/// Gives services that need a <see cref="TopLevel"/> (the launcher now; the folder picker and
/// clipboard later) the main window once the app has created it. Set and read on the UI thread.
/// </summary>
internal sealed class MainWindowHolder
{
    public TopLevel? Current { get; set; }
}

using Avalonia.Threading;

namespace Workbench.App.Threading;

/// <summary>
/// <see cref="IUiDispatcher"/> over Avalonia's UI-thread dispatcher. Work is posted at
/// Background priority, so input and rendering are served first and a burst of runtime events
/// cannot make the window stutter.
/// </summary>
internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Dispatcher.UIThread.Post(action, DispatcherPriority.Background);
    }
}

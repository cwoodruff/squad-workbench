namespace Workbench.App.Services;

/// <summary>
/// The two process-wide exception events: <see cref="AppDomain.UnhandledException"/> and
/// <see cref="TaskScheduler.UnobservedTaskException"/> (WB-029).
/// </summary>
/// <remarks>
/// A seam so that tests of the UI-thread path can install <see cref="GlobalExceptionHandler"/>
/// without also subscribing to events every other test in the process can raise. The app
/// registers <see cref="ProcessExceptionEvents"/>; its own tests raise both events for real.
/// </remarks>
internal interface IProcessExceptionEvents
{
    public void Subscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask);

    public void Unsubscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask);
}

/// <summary>The real process-wide events.</summary>
internal sealed class ProcessExceptionEvents : IProcessExceptionEvents
{
    public void Subscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask)
    {
        AppDomain.CurrentDomain.UnhandledException += appDomain;
        TaskScheduler.UnobservedTaskException += unobservedTask;
    }

    public void Unsubscribe(UnhandledExceptionEventHandler appDomain, EventHandler<UnobservedTaskExceptionEventArgs> unobservedTask)
    {
        AppDomain.CurrentDomain.UnhandledException -= appDomain;
        TaskScheduler.UnobservedTaskException -= unobservedTask;
    }
}

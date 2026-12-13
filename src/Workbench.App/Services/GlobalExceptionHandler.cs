using Avalonia.Threading;
using Microsoft.Extensions.Logging;

namespace Workbench.App.Services;

/// <summary>
/// Catches exceptions nothing else handled, logs them and shows them on the
/// <see cref="ErrorSurface"/> (WB-029). Exceptions on the UI thread, which is where view model
/// commands and bindings run, are marked handled so the app keeps running. Unobserved task
/// exceptions are marked observed. An exception on another thread that reaches the AppDomain
/// ends the process whatever is done here, so it is only logged, as critical.
/// </summary>
internal sealed partial class GlobalExceptionHandler : IDisposable
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    private readonly ErrorSurface _errorSurface;
    private readonly Dispatcher _dispatcher;
    private bool _installed;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, ErrorSurface errorSurface)
        : this(logger, errorSurface, Dispatcher.UIThread)
    {
    }

    internal GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger, ErrorSurface errorSurface, Dispatcher dispatcher)
    {
        _logger = logger;
        _errorSurface = errorSurface;
        _dispatcher = dispatcher;
    }

    /// <summary>Subscribes to the UI thread, AppDomain and TaskScheduler events. A second call does nothing.</summary>
    public void Install()
    {
        if (_installed)
        {
            return;
        }

        _dispatcher.UnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _installed = true;
    }

    public void Dispose()
    {
        if (!_installed)
        {
            return;
        }

        _dispatcher.UnhandledException -= OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _installed = false;
    }

    /// <summary>The text the banner shows: the exception type only. Details stay in the log.</summary>
    internal static string DescribeForUser(Exception? exception) =>
        $"Something went wrong ({exception?.GetType().Name ?? "unknown error"}). "
        + "Squad Workbench is still running. Details are in the log.";

    internal void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogUnhandled(e.Exception, "UI thread");
        e.Handled = true;
        Show(e.Exception);
    }

    internal void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogUnhandled(e.Exception, "background task");
        e.SetObserved();
        Show(e.Exception);
    }

    internal void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception;
        if (e.IsTerminating)
        {
            LogTerminating(exception);
            return;
        }

        LogUnhandled(exception, "AppDomain");
        Show(exception);
    }

    private void Show(Exception? exception)
    {
        var message = DescribeForUser(exception);
        if (_dispatcher.CheckAccess())
        {
            _errorSurface.Report(message);
        }
        else
        {
            _dispatcher.Post(() => _errorSurface.Report(message));
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Unhandled exception on the {Source}; the app keeps running")]
    private partial void LogUnhandled(Exception? exception, string source);

    [LoggerMessage(EventId = 2, Level = LogLevel.Critical, Message = "Unhandled exception on another thread is ending the process")]
    private partial void LogTerminating(Exception? exception);
}

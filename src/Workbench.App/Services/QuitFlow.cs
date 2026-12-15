using Microsoft.Extensions.Logging;
using Workbench.App.Sessions;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;

namespace Workbench.App.Services;

/// <summary>
/// Hide to tray on close and the explicit quit (WB-042, FR-11). Closing the window hides it while
/// a tray icon is reachable, and follows the quit flow when none is: a hidden window with no tray
/// would strand the app. Quit exits at once when nothing runs; otherwise it asks, stops every
/// session, checks that none is left, and only then exits. If a session will not stop, the app
/// stays open and says so instead of leaving an agent process behind. Use it on the UI thread.
/// </summary>
internal sealed partial class QuitFlow : IQuitFlow
{
    private readonly ISessionManager _sessions;
    private readonly IApprovalBroker _broker;
    private readonly IQuitConfirmation _confirmation;
    private readonly IAppShell _shell;
    private readonly Func<bool> _trayAvailable;
    private readonly ErrorSurface _errors;
    private readonly ILogger<QuitFlow> _logger;
    private bool _busy;

    public QuitFlow(
        ISessionManager sessions,
        IApprovalBroker broker,
        IQuitConfirmation confirmation,
        IAppShell shell,
        Func<bool> trayAvailable,
        ErrorSurface errors,
        ILogger<QuitFlow> logger)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(confirmation);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(trayAvailable);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(logger);

        _sessions = sessions;
        _broker = broker;
        _confirmation = confirmation;
        _shell = shell;
        _trayAvailable = trayAvailable;
        _errors = errors;
        _logger = logger;
    }

    /// <summary>True once the app is on its way out; the window may then close for real.</summary>
    public bool IsExiting { get; private set; }

    /// <summary>Called when the lifetime itself starts shutting down (system shutdown, sign-out, signal).</summary>
    public void MarkExiting() => IsExiting = true;

    /// <summary>
    /// Handles the user closing the main window. Returns true when the close must be cancelled
    /// (the window was hidden or the quit flow started); false when it may go ahead.
    /// </summary>
    public bool OnWindowClosing(bool byUser)
    {
        if (IsExiting || !byUser)
        {
            return false;
        }

        if (_trayAvailable())
        {
            _shell.HideMainWindow();
        }
        else
        {
            _ = RequestQuitAsync();
        }

        return true;
    }

    public async Task RequestQuitAsync()
    {
        if (IsExiting || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var running = CountRunning();
            if (running > 0)
            {
                // The confirmation needs the window to be seen.
                _shell.ShowMainWindow();
                if (!await _confirmation.ConfirmAsync(running).ConfigureAwait(true))
                {
                    return;
                }

                if (!await StopSessionsAsync().ConfigureAwait(true))
                {
                    return;
                }
            }

            IsExiting = true;
            _shell.Exit();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogQuitFailed(exception);
            _errors.Report("Squad Workbench could not quit. Try again.");
        }
        finally
        {
            _busy = false;
        }
    }

    private int CountRunning() => _sessions.List().Count(session => !SessionText.IsFinished(session.Status));

    /// <summary>
    /// Denies every pending approval. Stopping a session takes a grace period, and a click on Allow
    /// during it would let an action run that the user is quitting to prevent. Denial comes first,
    /// and anything announced while the sessions stop is denied as it appears.
    /// </summary>
    private void DenyPendingApprovals()
    {
        foreach (var request in _broker.Pending)
        {
            try
            {
                _broker.Decide(request.Id, ApprovalDecision.Deny);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                LogDenyFailed(exception);
            }
        }
    }

    private void OnPendingChangedWhileQuitting(object? sender, EventArgs e) => DenyPendingApprovals();

    private async Task<bool> StopSessionsAsync()
    {
        _broker.PendingChanged += OnPendingChangedWhileQuitting;
        try
        {
            DenyPendingApprovals();
            await _sessions.StopAllAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogStopFailed(exception);
        }
        finally
        {
            _broker.PendingChanged -= OnPendingChangedWhileQuitting;
            DenyPendingApprovals();
        }

        var left = CountRunning();
        if (left == 0)
        {
            return true;
        }

        _errors.Report(left == 1
            ? "A session did not stop, so Squad Workbench is still open. Try quitting again."
            : $"{left} sessions did not stop, so Squad Workbench is still open. Try quitting again.");
        return false;
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Stopping the sessions failed during quit")]
    private partial void LogStopFailed(Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Denying a pending approval failed during quit")]
    private partial void LogDenyFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "The quit flow failed")]
    private partial void LogQuitFailed(Exception exception);
}

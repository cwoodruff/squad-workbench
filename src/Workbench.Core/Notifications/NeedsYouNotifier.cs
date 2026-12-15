using Microsoft.Extensions.Logging;
using Workbench.Core.Sessions;

namespace Workbench.Core.Notifications;

/// <summary>
/// Raises one notification for each approval that arrives and each session that starts awaiting input
/// (WB-043, FR-12): at most once per item, and none while the notifications setting is off. It follows
/// <see cref="NeedsYouList"/>, the one source the inbox and the tray read.
/// </summary>
/// <remarks>
/// "Once per item" is the approval's id, or the session plus the moment it began waiting (a session that
/// answers and then waits again is a new item). An item seen while the setting is off or the service is
/// unsupported counts as seen, so turning the setting on later does not announce old items. A failure to
/// notify is logged and never reaches the caller or the list.
/// </remarks>
public sealed partial class NeedsYouNotifier : IDisposable
{
    private readonly NeedsYouList _list;
    private readonly ISessionManager _sessions;
    private readonly INotificationService _service;
    private readonly Func<bool> _enabled;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _seen = [];
    private bool _disposed;

    /// <summary>Starts following <paramref name="list"/>.</summary>
    /// <param name="list">What needs the user.</param>
    /// <param name="sessions">Names the project of each item.</param>
    /// <param name="service">Raises the notifications.</param>
    /// <param name="logger">Receives failures to notify.</param>
    /// <param name="enabled">Reads the notifications setting each time, so a change applies without a restart.</param>
    public NeedsYouNotifier(
        NeedsYouList list,
        ISessionManager sessions,
        INotificationService service,
        Func<bool> enabled,
        ILogger<NeedsYouNotifier> logger)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(enabled);
        ArgumentNullException.ThrowIfNull(logger);

        _list = list;
        _sessions = sessions;
        _service = service;
        _enabled = enabled;
        _logger = logger;
        list.Changed += OnChanged;
        Evaluate();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _list.Changed -= OnChanged;
    }

    private void OnChanged(object? sender, EventArgs e) => Evaluate();

    /// <summary>Never throws: a notification is a bonus, and this runs inside the list's change event and at startup.</summary>
    private void Evaluate()
    {
        try
        {
            EvaluateCore();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogEvaluateFailed(_logger, ex);
        }
    }

    private void EvaluateCore()
    {
        var toSend = new List<Notification>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var current = new HashSet<string>();
            var announce = _service.IsSupported && ReadSetting();
            foreach (var item in _list.Items)
            {
                var notification = Build(item);
                current.Add(notification.Key);
                if (_seen.Add(notification.Key) && announce)
                {
                    toSend.Add(notification);
                }
            }

            _seen.IntersectWith(current);
        }

        foreach (var notification in toSend)
        {
            _ = SendAsync(notification);
        }
    }

    private bool ReadSetting()
    {
        try
        {
            return _enabled();
        }
        catch (Exception ex)
        {
            LogSettingUnreadable(_logger, ex);
            return false;
        }
    }

    private Notification Build(NeedsYouItem item)
    {
        var directory = _sessions.Find(item.SessionId)?.WorkingDirectory ?? string.Empty;
        return item.Kind == NeedsYouKind.Approval && item.Approval is { } request
            ? NotificationText.ForApproval(request, directory)
            : NotificationText.ForInput(item.SessionId, item.Since, directory);
    }

    private async Task SendAsync(Notification notification)
    {
        try
        {
            await _service.NotifyAsync(notification).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogNotifyFailed(_logger, ex);
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Could not read the notifications setting; no notification was raised.")]
    private static partial void LogSettingUnreadable(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Could not work out which notifications to raise.")]
    private static partial void LogEvaluateFailed(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "A notification could not be raised.")]
    private static partial void LogNotifyFailed(ILogger logger, Exception exception);
}

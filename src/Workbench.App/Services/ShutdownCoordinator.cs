using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Workbench.App.Services;

/// <summary>
/// Stops the host before the app exits (M1 design review, WB-029). The first shutdown request is
/// cancelled; the host is stopped and disposed, which disposes the service provider and with it
/// every session once WB-027 registers them; then the app shuts down. Nothing blocks on async
/// work. Use it on the UI thread.
/// </summary>
internal sealed partial class ShutdownCoordinator(IHost host, ILogger<ShutdownCoordinator> logger)
{
    private Task? _stopping;

    /// <summary>True once the host is stopped and disposed and shutdown may go ahead.</summary>
    public bool HostStopped { get; private set; }

    /// <summary>The stop in progress, or null before the first request.</summary>
    public Task? Stopping => _stopping;

    /// <summary>Handles <see cref="IClassicDesktopStyleApplicationLifetime.ShutdownRequested"/>.</summary>
    public void OnShutdownRequested(ShutdownRequestedEventArgs e, Action shutdown)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(shutdown);

        if (HostStopped)
        {
            return;
        }

        e.Cancel = true;
        _stopping ??= StopThenShutdownAsync(shutdown);
    }

    private async Task StopThenShutdownAsync(Action shutdown)
    {
        try
        {
            await host.StopAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogStopFailed(exception);
        }

        try
        {
            if (host is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(true);
            }
            else
            {
                host.Dispose();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogStopFailed(exception);
        }

        HostStopped = true;
        shutdown();
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Stopping the host failed; shutting down anyway")]
    private partial void LogStopFailed(Exception exception);
}

using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Workbench.Core.Settings;

/// <summary>
/// Tells <see cref="IOptionsMonitor{TOptions}"/> that <see cref="WorkbenchSettings"/> changed.
/// <see cref="SettingsStore"/> calls <see cref="NotifyChanged"/> after every load and save, so
/// the monitor drops its cached value and calls its <c>OnChange</c> listeners.
/// </summary>
internal sealed class SettingsChangeTokenSource : IOptionsChangeTokenSource<WorkbenchSettings>, IDisposable
{
    private CancellationTokenSource _current = new();

    public string? Name => Options.DefaultName;

    public IChangeToken GetChangeToken() => new CancellationChangeToken(Volatile.Read(ref _current).Token);

    /// <summary>Fires the token handed out so far and starts a new one.</summary>
    public void NotifyChanged()
    {
        // The fired source is not disposed: a consumer may still register on its token, which
        // then runs the callback at once.
        var fired = Interlocked.Exchange(ref _current, new CancellationTokenSource());
        fired.Cancel();
    }

    public void Dispose() => Volatile.Read(ref _current).Dispose();
}

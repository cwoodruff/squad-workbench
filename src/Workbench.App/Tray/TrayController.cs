using System.Collections.Specialized;
using Microsoft.Extensions.Logging;
using Workbench.App.Approvals;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.Threading;

namespace Workbench.App.Tray;

/// <summary>
/// Keeps the tray icon in step with the sessions and the Needs you list (WB-041, FR-10). It
/// follows the two UI-thread feeds, so a change reaches the icon one feed flush (50 ms) plus one
/// UI turn after the manager reports it, and the presenter is only called when what it shows
/// changed. When the icon cannot be created the app carries on without it: nothing here throws.
/// </summary>
internal sealed partial class TrayController : IDisposable
{
    private readonly NeedsYouFeed _needsYou;
    private readonly SessionFeed _sessions;
    private readonly ITrayPresenter _presenter;
    private readonly IAppShell _shell;
    private readonly IQuitFlow _quit;
    private readonly INavigator _navigator;
    private readonly IUiDispatcher _ui;
    private readonly ILogger<TrayController> _logger;
    private TrayStatus? _shown;
    private bool _started;
    private bool _disposed;

    public TrayController(
        NeedsYouFeed needsYou,
        SessionFeed sessions,
        ITrayPresenter presenter,
        IAppShell shell,
        IQuitFlow quit,
        INavigator navigator,
        IUiDispatcher ui,
        ILogger<TrayController> logger)
    {
        ArgumentNullException.ThrowIfNull(needsYou);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(presenter);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(quit);
        ArgumentNullException.ThrowIfNull(navigator);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(logger);

        _needsYou = needsYou;
        _sessions = sessions;
        _presenter = presenter;
        _shell = shell;
        _quit = quit;
        _navigator = navigator;
        _ui = ui;
        _logger = logger;
    }

    /// <summary>
    /// True when the tray icon exists and the user can reach it. While false the window is the only
    /// way into the app, so closing it must not hide it (WB-042).
    /// </summary>
    public bool IsAvailable { get; private set; }

    /// <summary>The status the icon shows now, or null before <see cref="Start"/> or without a tray.</summary>
    public TrayStatus? Shown => _shown;

    /// <summary>Creates the icon and starts following. Call it once, on the UI thread.</summary>
    public void Start()
    {
        UiThread.Require(_ui);
        if (_started)
        {
            return;
        }

        _started = true;
        var initial = Compute();
        try
        {
            IsAvailable = _presenter.TryCreate(new TrayMenuActions(OpenWindow, OpenNeedsYou, () => _ = _quit.RequestQuitAsync()), initial);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            IsAvailable = false;
            LogTrayFailed(exception);
        }

        if (!IsAvailable)
        {
            LogNoTray();
            return;
        }

        _shown = initial;
        ((INotifyCollectionChanged)_sessions.Sessions).CollectionChanged += OnChanged;
        ((INotifyCollectionChanged)_needsYou.Entries).CollectionChanged += OnChanged;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ((INotifyCollectionChanged)_sessions.Sessions).CollectionChanged -= OnChanged;
        ((INotifyCollectionChanged)_needsYou.Entries).CollectionChanged -= OnChanged;
        _presenter.Dispose();
    }

    private TrayStatus Compute() => TrayStatus.From(_sessions.Sessions, _needsYou.Entries.Count);

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var status = Compute();
        if (status == _shown)
        {
            return;
        }

        _shown = status;
        try
        {
            _presenter.Update(status);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LogTrayFailed(exception);
        }
    }

    private void OpenWindow() => _shell.ShowMainWindow();

    private void OpenNeedsYou()
    {
        _navigator.Show(AppPage.NeedsYou);
        _shell.ShowMainWindow();
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "The tray icon could not be created or updated; the app carries on without it")]
    private partial void LogTrayFailed(Exception exception);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "No tray icon is available; the window is the only way into the app")]
    private partial void LogNoTray();
}

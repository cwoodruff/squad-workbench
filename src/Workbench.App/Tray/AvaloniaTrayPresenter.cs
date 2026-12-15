using Avalonia;
using Avalonia.Controls;
using Workbench.App.Platform;

namespace Workbench.App.Tray;

/// <summary>
/// <see cref="ITrayPresenter"/> over Avalonia's <see cref="TrayIcon"/> and a native menu (Spike C).
/// </summary>
/// <remarks>
/// Avalonia cannot say whether a tray host exists. On macOS and Windows the icon is reliably there,
/// so it counts as available. On Linux a missing status notifier host makes the icon silently
/// invisible and Spike C did not test it, so there it is shown but not relied on: the window
/// stays the way into the app and closing it quits.
/// </remarks>
internal sealed class AvaloniaTrayPresenter(HostPlatform platform) : ITrayPresenter
{
    private TrayIcon? _tray;
    private NativeMenuItem? _needsYou;

    public bool TryCreate(TrayMenuActions actions, TrayStatus initial)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(initial);

        if (Application.Current is not { } app)
        {
            return false;
        }

        try
        {
            _needsYou = Item(initial.NeedsYouMenuText, actions.NeedsYou);
            var menu = new NativeMenu();
            menu.Items.Add(Item("Open Squad Workbench", actions.Open));
            menu.Items.Add(_needsYou);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(Item("Quit", actions.Quit));

            _tray = new TrayIcon
            {
                Icon = TrayIconRenderer.Render(initial),
                ToolTipText = initial.Tooltip,
                Menu = menu,
                IsVisible = true,
            };
            _tray.Clicked += (_, _) => actions.Open();
            TrayIcon.SetIcons(app, [_tray]);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Dispose();
            _ = exception;
            return false;
        }

        return platform.OperatingSystem != HostOperatingSystem.Linux;
    }

    public void Update(TrayStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        if (_tray is null)
        {
            return;
        }

        _tray.Icon = TrayIconRenderer.Render(status);
        _tray.ToolTipText = status.Tooltip;
        if (_needsYou is not null)
        {
            _needsYou.Header = status.NeedsYouMenuText;
        }
    }

    public void Dispose()
    {
        if (_tray is not null)
        {
            _tray.IsVisible = false;
            _tray.Dispose();
            _tray = null;
        }
    }

    private static NativeMenuItem Item(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) => action();
        return item;
    }
}

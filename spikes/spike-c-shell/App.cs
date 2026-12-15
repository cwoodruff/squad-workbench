using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace SpikeC;

internal enum ShellState { Idle, Running, NeedsYou }

internal sealed class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _lifetime;
    private TrayIcon? _tray;
    private Window? _window;
    private bool _quitting;
    private ShellState _state = ShellState.Idle;
    private int _pending;

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _lifetime = desktop;

            // FR-11: closing the window must not end the process.
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.ShutdownRequested += (_, e) =>
                Log.Write($"lifetime ShutdownRequested (for example Cmd+Q or OS logout) quitting={_quitting} cancel={e.Cancel}");
            desktop.Exit += (_, e) => Log.Write($"lifetime Exit code={e.ApplicationExitCode}");

            _window = CreateWindow();
            desktop.MainWindow = _window;
            _window.Show();

            CreateTray();
            Notifiers.Initialize();
            Control.Start(Program.ArgValue("--control"), Execute);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private Window CreateWindow()
    {
        var window = new Window
        {
            Title = "Spike C shell",
            Width = 420,
            Height = 260,
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "Spike C (WB-009). Close this window: it hides, the process stays.", TextWrapping = TextWrapping.Wrap },
                    Button("State: idle", () => SetState(ShellState.Idle)),
                    Button("State: running", () => SetState(ShellState.Running)),
                    Button("State: needs you (count 3)", () => { SetState(ShellState.NeedsYou); SetPending(3); }),
                    Button("Notify with every backend", () => Notifiers.NotifyAll("Spike C", "Something needs you")),
                },
            },
        };

        window.Closing += (_, e) =>
        {
            if (_quitting)
            {
                Log.Write("window Closing during quit: allowed");
                return;
            }

            e.Cancel = true;
            window.Hide();
            Log.Write($"window Closing cancelled and window hidden (IsVisible={window.IsVisible}, reason={e.CloseReason})");
        };
        return window;
    }

    private static Button Button(string text, Action onClick)
    {
        var button = new Button { Content = text, HorizontalAlignment = HorizontalAlignment.Stretch };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void CreateTray()
    {
        var menu = new NativeMenu();
        menu.Items.Add(MenuItem("Open", ShowWindow));
        menu.Items.Add(MenuItem("Needs you", () => { ShowWindow(); Log.Write("menu: Needs you (inbox would open here)"); }));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Spike: state idle", () => SetState(ShellState.Idle)));
        menu.Items.Add(MenuItem("Spike: state running", () => SetState(ShellState.Running)));
        menu.Items.Add(MenuItem("Spike: state needs you + count", () => { SetState(ShellState.NeedsYou); SetPending(_pending + 1); }));
        menu.Items.Add(MenuItem("Spike: notify (all backends)", () => Notifiers.NotifyAll("Spike C", "Something needs you")));
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(MenuItem("Quit", Quit));

        _tray = new TrayIcon
        {
            Icon = RenderIcon(_state, _pending),
            ToolTipText = "Spike C: idle",
            Menu = menu,
            IsVisible = true,
        };
        _tray.Clicked += (_, _) => Log.Write("tray Clicked event");
        TrayIcon.SetIcons(this, [_tray]);
        Log.Write($"tray created: IsVisible={_tray.IsVisible} menuItems={menu.Items.Count}");
    }

    private static NativeMenuItem MenuItem(string header, Action action)
    {
        var item = new NativeMenuItem(header);
        item.Click += (_, _) =>
        {
            Log.Write($"menu click: {header}");
            action();
        };
        return item;
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        _window.Activate();
        Log.Write($"window shown (IsVisible={_window.IsVisible})");
    }

    private void Quit()
    {
        // FR-11 asks for a confirmation when sessions are running. The spike does not model sessions.
        Log.Write("quit requested");
        _quitting = true;
        if (_tray is not null)
        {
            _tray.IsVisible = false;
        }

        _lifetime?.Shutdown(0);
    }

    private void SetState(ShellState state)
    {
        _state = state;
        if (state != ShellState.NeedsYou)
        {
            _pending = 0;
        }

        UpdateTray();
    }

    private void SetPending(int count)
    {
        _pending = count;
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (_tray is null)
        {
            return;
        }

        _tray.Icon = RenderIcon(_state, _pending);
        _tray.ToolTipText = _pending > 0 ? $"Spike C: {_state}, {_pending} pending" : $"Spike C: {_state}";
        Log.Write($"tray updated: state={_state} pending={_pending} tooltip='{_tray.ToolTipText}' iconSet={_tray.Icon is not null}");
    }

    // Three states drawn at run time. A pending count, when > 0, is drawn into the same bitmap,
    // because Avalonia's TrayIcon has no badge or title property.
    internal static WindowIcon RenderIcon(ShellState state, int pending)
    {
        const int size = 64;
        var fill = state switch
        {
            ShellState.Idle => Brushes.Gray,
            ShellState.Running => Brushes.DodgerBlue,
            _ => Brushes.OrangeRed,
        };

        using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawEllipse(fill, null, new Point(size / 2.0, size / 2.0), 28, 28);
            if (pending > 0)
            {
                var text = new FormattedText(
                    pending > 9 ? "9+" : pending.ToString(CultureInfo.InvariantCulture),
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold),
                    40,
                    Brushes.White);
                context.DrawText(text, new Point((size - text.Width) / 2, (size - text.Height) / 2));
            }
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream);
        stream.Position = 0;
        return new WindowIcon(stream);
    }

    // Control channel so the spike can be driven without a mouse. Runs on the UI thread.
    private void Execute(string command)
    {
        var parts = command.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return;
        }

        Log.Write($"control: {command}");
        switch (parts[0])
        {
            case "close":
                _window?.Close();
                break;
            case "show":
                ShowWindow();
                break;
            case "state":
                SetState(parts.Length > 1 && parts[1] == "running" ? ShellState.Running
                    : parts.Length > 1 && parts[1] == "needs" ? ShellState.NeedsYou
                    : ShellState.Idle);
                break;
            case "count":
                SetPending(int.Parse(parts[1], CultureInfo.InvariantCulture));
                break;
            case "labscheck":
                Notifiers.LabsOnlyCheck();
                break;
            case "notify":
                Notifiers.Notify(parts.Length > 1 ? parts[1] : "all", "Spike C", "Something needs you");
                break;
            case "status":
                Log.Write($"status: window IsVisible={_window?.IsVisible} tray IsVisible={_tray?.IsVisible} state={_state} pending={_pending}");
                if (OperatingSystem.IsMacOS())
                {
                    MacInterop.LogOwnWindows();
                }

                break;
            case "menu":
                // Raise the tray menu item's own Click handler, as a click on it would.
                var header = parts.Length > 1 ? parts[1] : "";
                var item = _tray?.Menu?.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == header);
                if (item is null)
                {
                    Log.Write($"menu item not found: {header}");
                }
                else
                {
                    InvokeMenuItem(item);
                }

                break;
            case "quit":
                Quit();
                break;
            default:
                Log.Write($"unknown command: {parts[0]}");
                break;
        }
    }

    private static void InvokeMenuItem(NativeMenuItem item)
    {
        // The native menu exporter (the macOS status item menu, the Windows/Linux tray menu) calls
        // INativeMenuItemExporterEventsImplBridge.RaiseClicked when the user picks an item. Call the same.
        var bridge = typeof(NativeMenuItem).GetInterface("Avalonia.Controls.INativeMenuItemExporterEventsImplBridge");
        var raise = bridge?.GetMethod("RaiseClicked");
        if (raise is null)
        {
            Log.Write("INativeMenuItemExporterEventsImplBridge.RaiseClicked not found");
            return;
        }

        Log.Write($"invoking {bridge!.Name}.RaiseClicked on '{item.Header}'");
        raise.Invoke(item, null);
    }

    internal static void Post(Action action) => Dispatcher.UIThread.Post(action);
}

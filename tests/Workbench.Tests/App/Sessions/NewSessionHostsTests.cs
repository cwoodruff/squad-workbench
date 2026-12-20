using System.Collections.Concurrent;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.ViewModels.Squad;
using Workbench.App.Views;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-057 (FR-18, FR-02) in the New session flow: once the folder is detected as a Squad project, the
/// hosts in the project's own config are read through <see cref="ISquadClientsReader"/>. When
/// <c>clients</c> exists and leaves out Copilot, a warning and <c>squad client add copilot</c> are
/// shown. The read never holds up Start (AC 3, risk 13, Ripley's #57 ruling guard (c)), it is
/// cancelled with the folder, and any failure shows no warning. Text is shown safely (SEC-10).
/// </summary>
[Trait("Category", "WB-057")]
public sealed class NewSessionHostsTests(HeadlessSetup headless) : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("wb-newsession-hosts-");

    public void Dispose() => _root.Delete(recursive: true);

    private string SquadFolder(string name, string? config)
    {
        var path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(Path.Combine(path, ".squad"));
        if (config is not null)
        {
            File.WriteAllText(Path.Combine(path, ".squad", "config.json"), config);
        }

        return path;
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root.FullName, name)).FullName;

    private static TestAppHost With(IProjectDetector? detector = null, ISquadClientsReader? clients = null) =>
        new(services =>
        {
            if (detector is not null)
            {
                services.AddSingleton(detector);
            }

            if (clients is not null)
            {
                services.AddSingleton(clients);
            }
        });

    private static NewSessionViewModel Create(TestAppHost app) => app.Get<NewSessionViewModelFactory>().Create();

    /// <summary>
    /// Runs <paramref name="test"/> on the headless UI thread with <see cref="HeadlessUiTurns"/> installed,
    /// so every wait wakes on the event itself: work the screen posts back to the UI thread, or a fake
    /// recording a call (Kane R2 on #266). The hang guard fails the test; it is never a pass condition.
    /// </summary>
    private Task Run(Action<HeadlessUiTurns> test) => headless.RunAsync(() =>
    {
        using var ui = HeadlessUiTurns.Install();
        test(ui);
    });

    /// <summary>
    /// Starts the test's own probes for <see cref="ScheduledTaskTracker"/>, with the tracker open: a
    /// synchronous <c>Task.Run</c>, whose task raises TaskScheduled, and one whose lambda awaits, whose
    /// returned task (the proxy for the async lambda) raises TraceOperationBegin. <see cref="Settle"/>
    /// checks that the tracker recorded each probe's own task id for its event.
    /// </summary>
    private static (Task Sync, Task Async) StartProbes() => (
        Task.Run(() => { }, TestContext.Current.CancellationToken),
        Task.Run(async () => await Task.Yield(), TestContext.Current.CancellationToken));

    /// <summary>
    /// After the screen was closed with <paramref name="tracker"/> open: runs what the close posted to
    /// either UI queue while the close's marker still applies, then lets every task and async operation
    /// the close started end (on the task events, not a timer), then runs the UI queues once more. Checks
    /// that the tracker saw both of <paramref name="probes"/> (<see cref="StartProbes"/>): the scheduled
    /// task and the begun async operation. So a tracker that stops seeing either event fails the test
    /// instead of passing it (Kane R3 on #266).
    /// </summary>
    private static void Settle(HeadlessUiTurns ui, TestAppHost app, ScheduledTaskTracker tracker, (Task Sync, Task Async) probes)
    {
        var manual = (ManualUiDispatcher)app.Get<Workbench.App.Threading.IUiDispatcher>();
        ui.Drain();
        manual.Drain();
        tracker.Close();
        tracker.WaitForAll(ui);
        ui.Drain();
        manual.Drain();

        Assert.True(probes.Sync.IsCompleted);
        Assert.True(tracker.Scheduled >= 1, "The task tracker did not see the probe's Task.Run.");
        Assert.True(tracker.SawScheduled(probes.Sync), "The task tracker did not see the probe's Task.Run scheduled.");
        Assert.True(tracker.OperationsBegun >= 1, "The task tracker did not see the async probe's operation begin.");
        Assert.True(tracker.SawBegin(probes.Async), "The task tracker did not see the async probe's operation begin.");

        // An operation's end event can come before its task is marked complete, so wake on the completion itself.
        _ = probes.Async.ContinueWith(_ => ui.Wake(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        ui.RunUntil(() => probes.Async.IsCompleted);
        Assert.True(probes.Async.IsCompletedSuccessfully);
    }

    // ---- AC 1 and AC 2, through the real detector and the real hosts reader ----

    /// <summary>AC 1: a fixture project configured only for another host shows the warning and the command.</summary>
    [Fact]
    public Task AFixtureProjectConfiguredOnlyForAnotherHostShowsTheWarning() => Run(ui =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("claude-only", """{ "version": 1, "clients": ["claude"] }""");
        ui.RunUntil(() => vm.FinishedHostReads == 1);

        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
        Assert.Equal("squad client add copilot", vm.AddCopilotCommand);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
    });

    /// <summary>AC 2: a project whose config has no clients key shows no warning; neither does one with Copilot.</summary>
    [Theory]
    [InlineData("""{ "version": 1, "defaultModel": "claude-sonnet-4.5" }""")]
    [InlineData("""{ "version": 1, "clients": ["copilot", "claude"] }""")]
    public Task AProjectWithNoClientsKeyOrWithCopilotShowsNoWarning(string config) => Run(ui =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("no-warning", config);
        ui.RunUntil(() => vm.FinishedHostReads == 1);

        Assert.Null(vm.HostsWarning);
        Assert.Null(vm.AddCopilotCommand);
    });

    [Fact]
    public Task ASquadProjectWithNoConfigShowsNoWarning() => Run(ui =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("no-config", config: null);
        ui.RunUntil(() => vm.FinishedHostReads == 1);

        Assert.Null(vm.HostsWarning);
    });

    // ---- AC 3 and risk 13, guard (c): the read never holds up Start ----

    /// <summary>
    /// Guard (c): with a hosts read that never completes, the folder check still ends, Start is enabled,
    /// and starting completes and opens the session. The read is still pending afterwards.
    /// </summary>
    [Fact]
    public Task TheSessionStartsWhileTheHostsReadNeverCompletes() => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        using var vm = Create(app);
        var folder = Folder("hanging");
        vm.Folder = folder;
        ui.RunUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        ui.RunUntil(() => !vm.IsChecking && clients.Calls.Count == 1);
        vm.Prompt = "go";

        Assert.False(clients.Calls[0].Result.IsCompleted);
        Assert.True(vm.StartCommand.CanExecute(null));

        vm.StartCommand.Execute(null);
        ui.RunUntil(() => app.Sessions.Started.Count == 1 && !vm.IsStarting);

        Assert.Equal(folder, app.Sessions.Started.Single().WorkingDirectory);
        Assert.NotNull(app.Get<INavigator>().CurrentSession);
        Assert.Equal(0, vm.FinishedHostReads);
        Assert.False(clients.Calls[0].Result.IsCompleted);
        Assert.Null(vm.HostsWarning);
    });

    /// <summary>Risk 13: the hosts are read only after detection reports Squad, off the UI thread, for that project.</summary>
    [Fact]
    public Task TheHostsAreReadOnlyAfterDetectionReportsSquadAndOffTheUiThread() => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        using var vm = Create(app);

        var plain = Folder("plain");
        vm.Folder = plain;
        ui.RunUntil(() => detector.Calls.Count == 1);
        ui.Drain();
        Assert.Empty(clients.Calls);
        detector.Calls[0].Complete(ControlledProjectDetector.Plain(plain));
        ui.RunUntil(() => !vm.IsChecking);
        Assert.Empty(clients.Calls);
        Assert.False(vm.HostsReadStarted);

        var squad = Folder("squad");
        vm.Folder = squad;
        ui.RunUntil(() => detector.Calls.Count == 2);
        ui.Drain();
        Assert.Empty(clients.Calls);
        detector.Calls[1].Complete(ControlledProjectDetector.Squad(squad));
        ui.RunUntil(() => clients.Calls.Count == 1);

        var call = clients.Calls[0];
        Assert.Equal(squad, call.Project.WorkingDirectory);
        Assert.Equal(ProjectKind.Squad, call.Project.Kind);
        Assert.False(call.OnUiThread);

        call.Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        ui.RunUntil(() => vm.FinishedHostReads == 1);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    });

    /// <summary>A newer folder cancels the read and drops its late result; the warning goes with the old folder.</summary>
    [Fact]
    public Task ANewFolderCancelsTheReadAndDropsItsLateResult() => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        using var vm = Create(app);

        var first = Folder("first");
        vm.Folder = first;
        ui.RunUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(first));
        ui.RunUntil(() => clients.Calls.Count == 1);
        clients.Calls[0].Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        ui.RunUntil(() => vm.FinishedHostReads == 1);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);

        var second = Folder("second");
        vm.Folder = second;
        Assert.Null(vm.HostsWarning);
        ui.RunUntil(() => detector.Calls.Count == 2);
        detector.Calls[1].Complete(ControlledProjectDetector.Squad(second));
        ui.RunUntil(() => clients.Calls.Count == 2);

        var third = Folder("third");
        vm.Folder = third;
        Assert.True(clients.Calls[1].Token.IsCancellationRequested);

        // The reader ignores the token, so the stale result arrives anyway and must be dropped.
        clients.Calls[1].Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        ui.RunUntil(() => vm.FinishedHostReads == 2);
        Assert.Null(vm.HostsWarning);
    });

    [Fact]
    public Task ClosingTheScreenCancelsTheRead() => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        var vm = Create(app);
        var folder = Folder("closing");
        vm.Folder = folder;
        ui.RunUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        ui.RunUntil(() => clients.Calls.Count == 1);

        vm.Dispose();

        Assert.True(clients.Calls[0].Token.IsCancellationRequested);
    });

    public static TheoryData<string> ClosingStates => ["checking", "reading", "read"];

    /// <summary>
    /// Kane R1 on #266: closing the screen starts no hosts read, whatever state the folder is in. The
    /// main window disposes the screen when Start opens the session, so a read here would run on the
    /// session-start path, after the folder's own read was cancelled. The reader fails every call made
    /// after <see cref="ControlledClientsReader.Close"/>. Every task scheduled while the screen is
    /// disposed is followed to completion on the runtime's task events, and the UI queues are drained,
    /// before the assert, so a read through <c>Task.Run</c> is caught as surely as a direct one, with
    /// no timed wait.
    /// </summary>
    [Theory]
    [MemberData(nameof(ClosingStates))]
    public Task ClosingTheScreenStartsNoRead(string state) => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        var vm = Create(app);
        var folder = Folder("closing-" + state);
        vm.Folder = folder;
        ui.RunUntil(() => detector.Calls.Count == 1);
        if (state != "checking")
        {
            detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
            ui.RunUntil(() => clients.Calls.Count == 1);
        }

        if (state == "read")
        {
            clients.Calls[0].Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
            ui.RunUntil(() => vm.FinishedHostReads == 1);
            Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
        }

        var readsBefore = clients.Calls.Count;
        using var tracker = ScheduledTaskTracker.Open();

        // The instrument must see a Task.Run and an async operation of the test's own, or a read could slip past it.
        var probes = StartProbes();
        clients.Close();
        vm.Dispose();
        Settle(ui, app, tracker, probes);

        Assert.Empty(clients.CallsAfterClose);
        Assert.Equal(readsBefore, clients.Calls.Count);
    });

    public static TheoryData<string> MainWindowCloses => ["start", "cancel"];

    /// <summary>
    /// Kane R1 on #266, on the app's own path: the main window disposes the screen when Start opens
    /// the session, or when Cancel leaves it. Either way the folder's read is cancelled and no new read
    /// starts. Tasks scheduled on the UI thread until the screen is gone are followed to completion,
    /// as in <see cref="ClosingTheScreenStartsNoRead"/>.
    /// </summary>
    [Theory]
    [MemberData(nameof(MainWindowCloses))]
    public Task TheMainWindowClosesTheScreenWithoutARead(string close) => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        var main = app.Get<MainWindowViewModel>();
        app.Get<INavigator>().ShowNewSession();
        var vm = Assert.IsType<NewSessionViewModel>(main.Content);
        var folder = Folder("main-" + close);
        vm.Folder = folder;
        ui.RunUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        ui.RunUntil(() => !vm.IsChecking && clients.Calls.Count == 1);
        vm.Prompt = "go";

        using var tracker = ScheduledTaskTracker.Open();
        var probes = StartProbes();
        clients.Close();
        if (close == "start")
        {
            vm.StartCommand.Execute(null);
            ui.RunUntil(() => app.Sessions.Started.Count == 1 && !vm.IsStarting && !ReferenceEquals(main.Content, vm));
            Assert.NotNull(app.Get<INavigator>().CurrentSession);
        }
        else
        {
            vm.CancelCommand.Execute(null);
            ui.RunUntil(() => !ReferenceEquals(main.Content, vm));
        }

        Settle(ui, app, tracker, probes);
        Assert.True(clients.Calls[0].Token.IsCancellationRequested, "The main window did not close the screen.");
        Assert.Empty(clients.CallsAfterClose);
        Assert.Single(clients.Calls);
    });

    public static TheoryData<string> Failures => ["throws", "unreadable", "refused", "absent"];

    /// <summary>Any failure shows no warning, even when the failed read would otherwise have warned.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public Task AnyFailureShowsNoWarning(string failure) => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        using var vm = Create(app);
        var folder = Folder("failing-" + failure);
        vm.Folder = folder;
        ui.RunUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        ui.RunUntil(() => clients.Calls.Count == 1);

        var call = clients.Calls[0];
        switch (failure)
        {
            case "throws":
                call.Fail(new IOException("boom"));
                break;
            case "unreadable":
                call.Complete(new SquadClients(ConfigStatus.Unreadable, []));
                break;
            case "refused":
                call.Complete(new SquadClients(ConfigStatus.Refused, []));
                break;
            default:
                call.Complete(new SquadClients(ConfigStatus.Absent, []));
                break;
        }

        ui.RunUntil(() => vm.FinishedHostReads == 1);
        Assert.Null(vm.HostsWarning);
    });

    // ---- The view (SEC-10, accessibility) ----

    [Fact]
    public Task TheViewShowsTheWarningAndTheCommandAsPlainText() => Run(ui =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader(ui.Wake);
        using var app = With(new WakingDetector(detector, ui.Wake), clients);
        using var vm = Create(app);
        var view = new NewSessionView { DataContext = vm };
        var window = new Window { Width = 900, Height = 900, Content = view };
        window.Show();
        try
        {
            ui.Drain();
            Assert.False(Named<Border>(window, "HostsWarning").IsVisible);

            var folder = Folder("view");
            vm.Folder = folder;
            ui.RunUntil(() => detector.Calls.Count == 1);
            detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
            ui.RunUntil(() => clients.Calls.Count == 1);

            // A host name that got past Core is never shown here: the warning is fixed app text.
            clients.Calls[0].Complete(new SquadClients(ConfigStatus.Read, ["<b>evil</b>\u202E\u001b[31m"]));
            ui.RunUntil(() => vm.FinishedHostReads == 1);
            ui.Drain();

            Assert.True(Named<Border>(window, "HostsWarning").IsEffectivelyVisible);
            var warning = Named<TextBlock>(window, "HostsWarningText");
            Assert.Equal(SquadHosts.WarningText, warning.Text);
            Assert.Equal(SquadHosts.WarningText, AutomationProperties.GetName(warning));
            Assert.Empty(warning.Inlines ?? []);
            var command = Named<SelectableTextBlock>(window, "AddCopilotCommand");
            Assert.Equal("squad client add copilot", command.Text);
            Assert.Equal("Command to add Copilot: squad client add copilot", AutomationProperties.GetName(command));

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.Text is not null).Select(block => block.Text!).ToList();
            Assert.DoesNotContain(texts, text => text.Contains("evil", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");
}

/// <summary>
/// A hosts reader whose results the test completes by hand. It records the project, the token and
/// whether it was called on the UI thread, and ignores the token, so a test can deliver a stale result.
/// Each call wakes the test's UI wait. After <see cref="Close"/>, a call is also recorded in
/// <see cref="CallsAfterClose"/> and fails, so a test can show that closing the screen starts no read.
/// </summary>
internal sealed class ControlledClientsReader(Action? called = null) : ISquadClientsReader
{
    private readonly ConcurrentQueue<Call> _calls = new();
    private readonly ConcurrentQueue<Call> _afterClose = new();
    private volatile bool _closed;

    public IReadOnlyList<Call> Calls => [.. _calls];

    /// <summary>Calls made after <see cref="Close"/>: a read the closed screen started.</summary>
    public IReadOnlyList<Call> CallsAfterClose => [.. _afterClose];

    /// <summary>From now on every call is a failure, recorded in <see cref="CallsAfterClose"/>.</summary>
    public void Close() => _closed = true;

    public Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct)
    {
        var call = new Call(project, Dispatcher.UIThread.CheckAccess(), ct);
        _calls.Enqueue(call);
        if (_closed)
        {
            _afterClose.Enqueue(call);
            called?.Invoke();
            return Task.FromException<SquadClients>(new InvalidOperationException("The screen read the hosts after it was closed."));
        }

        called?.Invoke();
        return call.Result;
    }

    internal sealed class Call(ProjectInfo project, bool onUiThread, CancellationToken token)
    {
        private readonly TaskCompletionSource<SquadClients> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProjectInfo Project { get; } = project;

        public bool OnUiThread { get; } = onUiThread;

        public CancellationToken Token { get; } = token;

        public Task<SquadClients> Result => _result.Task;

        public void Complete(SquadClients clients) => _result.SetResult(clients);

        public void Fail(Exception exception) => _result.SetException(exception);
    }
}

/// <summary>
/// Passes each detection to <see cref="ControlledProjectDetector"/>, then wakes the test's UI wait:
/// the detector records its call on a pool thread, which posts nothing to the UI thread.
/// </summary>
internal sealed class WakingDetector(ControlledProjectDetector inner, Action called) : IProjectDetector
{
    public Task<ProjectDetection> DetectAsync(ProjectDetectionRequest request, CancellationToken ct)
    {
        var result = inner.DetectAsync(request, ct);
        called();
        return result;
    }
}

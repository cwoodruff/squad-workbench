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

    /// <summary>Runs UI jobs until <paramref name="done"/> holds; reads finish on other threads.</summary>
    private static void PumpUntil(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        Dispatcher.UIThread.RunJobs();
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting on the UI thread.");
            Thread.Sleep(5);
            Dispatcher.UIThread.RunJobs();
        }
    }

    // ---- AC 1 and AC 2, through the real detector and the real hosts reader ----

    /// <summary>AC 1: a fixture project configured only for another host shows the warning and the command.</summary>
    [Fact]
    public Task AFixtureProjectConfiguredOnlyForAnotherHostShowsTheWarning() => headless.RunAsync(() =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("claude-only", """{ "version": 1, "clients": ["claude"] }""");
        PumpUntil(() => vm.FinishedHostReads == 1);

        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
        Assert.Equal("squad client add copilot", vm.AddCopilotCommand);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
    });

    /// <summary>AC 2: a project whose config has no clients key shows no warning; neither does one with Copilot.</summary>
    [Theory]
    [InlineData("""{ "version": 1, "defaultModel": "claude-sonnet-4.5" }""")]
    [InlineData("""{ "version": 1, "clients": ["copilot", "claude"] }""")]
    public Task AProjectWithNoClientsKeyOrWithCopilotShowsNoWarning(string config) => headless.RunAsync(() =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("no-warning", config);
        PumpUntil(() => vm.FinishedHostReads == 1);

        Assert.Null(vm.HostsWarning);
        Assert.Null(vm.AddCopilotCommand);
    });

    [Fact]
    public Task ASquadProjectWithNoConfigShowsNoWarning() => headless.RunAsync(() =>
    {
        using var app = With();
        using var vm = Create(app);
        vm.Folder = SquadFolder("no-config", config: null);
        PumpUntil(() => vm.FinishedHostReads == 1);

        Assert.Null(vm.HostsWarning);
    });

    // ---- AC 3 and risk 13, guard (c): the read never holds up Start ----

    /// <summary>
    /// Guard (c): with a hosts read that never completes, the folder check still ends, Start is enabled,
    /// and starting completes and opens the session. The read is still pending afterwards.
    /// </summary>
    [Fact]
    public Task TheSessionStartsWhileTheHostsReadNeverCompletes() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        using var vm = Create(app);
        var folder = Folder("hanging");
        vm.Folder = folder;
        PumpUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        PumpUntil(() => !vm.IsChecking && clients.Calls.Count == 1);
        vm.Prompt = "go";

        Assert.False(clients.Calls[0].Result.IsCompleted);
        Assert.True(vm.StartCommand.CanExecute(null));

        vm.StartCommand.Execute(null);
        PumpUntil(() => app.Sessions.Started.Count == 1 && !vm.IsStarting);

        Assert.Equal(folder, app.Sessions.Started.Single().WorkingDirectory);
        Assert.NotNull(app.Get<INavigator>().CurrentSession);
        Assert.Equal(0, vm.FinishedHostReads);
        Assert.False(clients.Calls[0].Result.IsCompleted);
        Assert.Null(vm.HostsWarning);
    });

    /// <summary>Risk 13: the hosts are read only after detection reports Squad, off the UI thread, for that project.</summary>
    [Fact]
    public Task TheHostsAreReadOnlyAfterDetectionReportsSquadAndOffTheUiThread() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        using var vm = Create(app);

        var plain = Folder("plain");
        vm.Folder = plain;
        PumpUntil(() => detector.Calls.Count == 1);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(clients.Calls);
        detector.Calls[0].Complete(ControlledProjectDetector.Plain(plain));
        PumpUntil(() => !vm.IsChecking);
        Assert.Empty(clients.Calls);
        Assert.False(vm.HostsReadStarted);

        var squad = Folder("squad");
        vm.Folder = squad;
        PumpUntil(() => detector.Calls.Count == 2);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(clients.Calls);
        detector.Calls[1].Complete(ControlledProjectDetector.Squad(squad));
        PumpUntil(() => clients.Calls.Count == 1);

        var call = clients.Calls[0];
        Assert.Equal(squad, call.Project.WorkingDirectory);
        Assert.Equal(ProjectKind.Squad, call.Project.Kind);
        Assert.False(call.OnUiThread);

        call.Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        PumpUntil(() => vm.FinishedHostReads == 1);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    });

    /// <summary>A newer folder cancels the read and drops its late result; the warning goes with the old folder.</summary>
    [Fact]
    public Task ANewFolderCancelsTheReadAndDropsItsLateResult() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        using var vm = Create(app);

        var first = Folder("first");
        vm.Folder = first;
        PumpUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(first));
        PumpUntil(() => clients.Calls.Count == 1);
        clients.Calls[0].Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        PumpUntil(() => vm.FinishedHostReads == 1);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);

        var second = Folder("second");
        vm.Folder = second;
        Assert.Null(vm.HostsWarning);
        PumpUntil(() => detector.Calls.Count == 2);
        detector.Calls[1].Complete(ControlledProjectDetector.Squad(second));
        PumpUntil(() => clients.Calls.Count == 2);

        var third = Folder("third");
        vm.Folder = third;
        Assert.True(clients.Calls[1].Token.IsCancellationRequested);

        // The reader ignores the token, so the stale result arrives anyway and must be dropped.
        clients.Calls[1].Complete(new SquadClients(ConfigStatus.Read, ["claude"]));
        PumpUntil(() => vm.FinishedHostReads == 2);
        Assert.Null(vm.HostsWarning);
    });

    [Fact]
    public Task ClosingTheScreenCancelsTheRead() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        var vm = Create(app);
        var folder = Folder("closing");
        vm.Folder = folder;
        PumpUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        PumpUntil(() => clients.Calls.Count == 1);

        vm.Dispose();

        Assert.True(clients.Calls[0].Token.IsCancellationRequested);
    });

    public static TheoryData<string> Failures => ["throws", "unreadable", "refused", "absent"];

    /// <summary>Any failure shows no warning, even when the failed read would otherwise have warned.</summary>
    [Theory]
    [MemberData(nameof(Failures))]
    public Task AnyFailureShowsNoWarning(string failure) => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        using var vm = Create(app);
        var folder = Folder("failing-" + failure);
        vm.Folder = folder;
        PumpUntil(() => detector.Calls.Count == 1);
        detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
        PumpUntil(() => clients.Calls.Count == 1);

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

        PumpUntil(() => vm.FinishedHostReads == 1);
        Assert.Null(vm.HostsWarning);
    });

    // ---- The view (SEC-10, accessibility) ----

    [Fact]
    public Task TheViewShowsTheWarningAndTheCommandAsPlainText() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        var clients = new ControlledClientsReader();
        using var app = With(detector, clients);
        using var vm = Create(app);
        var view = new NewSessionView { DataContext = vm };
        var window = new Window { Width = 900, Height = 900, Content = view };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.False(Named<Border>(window, "HostsWarning").IsVisible);

            var folder = Folder("view");
            vm.Folder = folder;
            PumpUntil(() => detector.Calls.Count == 1);
            detector.Calls[0].Complete(ControlledProjectDetector.Squad(folder));
            PumpUntil(() => clients.Calls.Count == 1);

            // A host name that got past Core is never shown here: the warning is fixed app text.
            clients.Calls[0].Complete(new SquadClients(ConfigStatus.Read, ["<b>evil</b>\u202E\u001b[31m"]));
            PumpUntil(() => vm.FinishedHostReads == 1);
            Dispatcher.UIThread.RunJobs();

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
/// </summary>
internal sealed class ControlledClientsReader : ISquadClientsReader
{
    private readonly ConcurrentQueue<Call> _calls = new();

    public IReadOnlyList<Call> Calls => [.. _calls];

    public Task<SquadClients> ReadAsync(ProjectInfo project, CancellationToken ct)
    {
        var call = new Call(project, Dispatcher.UIThread.CheckAccess(), ct);
        _calls.Enqueue(call);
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

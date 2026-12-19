using System.Collections.Concurrent;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Workbench.App.Composition;
using Workbench.App.Platform;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;
using Workbench.Core.SquadContext;
using Workbench.Tests.Settings;

namespace Workbench.Tests.App.Sessions;

/// <summary>WB-032 acceptance: start in the chosen folder with the entered prompt, show the project kind first, show the fallback notice.</summary>
public sealed class NewSessionTests(HeadlessSetup headless) : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("wb-newsession-");

    public void Dispose() => _root.Delete(recursive: true);

    private string MakeFolder(string name, bool squad = false, bool git = false)
    {
        var path = Path.Combine(_root.FullName, name);
        Directory.CreateDirectory(path);
        if (squad)
        {
            Directory.CreateDirectory(Path.Combine(path, ".squad"));
        }

        if (git)
        {
            Directory.CreateDirectory(Path.Combine(path, ".git"));
        }

        return path;
    }

    private static NewSessionViewModel Create(TestAppHost app) => app.Get<NewSessionViewModelFactory>().Create();

    /// <summary>Runs UI jobs until <paramref name="done"/> holds; the folder check finishes on another thread.</summary>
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

    /// <summary>Waits for the folder check to finish and its result to reach the screen.</summary>
    private static void WaitForCheck(NewSessionViewModel vm) => PumpUntil(() => !vm.IsChecking);

    private static TestAppHost WithDetector(IProjectDetector detector) =>
        new(services => services.AddSingleton(detector));

    private static TestAppHost WithModelSelection() =>
        new(services => services.AddSingleton(new RuntimeCapabilities { ModelSelection = true }));

    [Fact]
    public Task StartingUsesTheChosenFolderAndPromptThenOpensTheSession() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var folder = MakeFolder("plain");
        using var vm = Create(app);
        vm.Folder = folder;
        WaitForCheck(vm);
        vm.Prompt = "line one\nline two";

        Assert.True(vm.StartCommand.CanExecute(null));
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var request = Assert.Single(app.Sessions.Started);
        Assert.Equal(folder, request.WorkingDirectory);
        Assert.Equal("line one\nline two", request.Prompt);
        Assert.Null(request.Agent);
        Assert.Null(request.Model);
        Assert.NotNull(app.Get<INavigator>().CurrentSession);
        Assert.Equal([folder], app.Recent.Load());
    });

    [Fact]
    public Task TheProjectKindAndAgentAreShownBeforeStarting() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);

        Assert.Contains("Choose a folder", vm.ProjectText, StringComparison.Ordinal);

        vm.Folder = MakeFolder("team", squad: true);

        WaitForCheck(vm);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
        Assert.Contains("'squad'", vm.AgentText, StringComparison.Ordinal);
        Assert.Empty(app.Sessions.Started);

        vm.Folder = MakeFolder("repo", git: true);

        WaitForCheck(vm);
        Assert.Contains("Plain git project", vm.ProjectText, StringComparison.Ordinal);
        Assert.Contains("automatic", vm.AgentText, StringComparison.Ordinal);

        vm.Folder = Path.Combine(_root.FullName, "missing");

        WaitForCheck(vm);
        Assert.Contains("does not exist", vm.ProjectText, StringComparison.Ordinal);
    });

    [Fact]
    public Task ASquadProjectRequestsTheSquadAgentAndAnExplicitAgentWins() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        vm.Folder = MakeFolder("team", squad: true);
        WaitForCheck(vm);
        vm.Prompt = "go";
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("squad", app.Sessions.Started[0].Agent);

        app.Get<INavigator>().Show(AppPage.Sessions);
        vm.Agent = "reviewer";
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("reviewer", app.Sessions.Started[1].Agent);
    });

    [Fact]
    public Task StartIsUnavailableWithoutAFolderThatExistsAndAPrompt() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.Folder = MakeFolder("a");

        WaitForCheck(vm);
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.Prompt = "   ";
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.Prompt = "work";
        Assert.True(vm.StartCommand.CanExecute(null));

        vm.Folder = Path.Combine(_root.FullName, "nope");

        WaitForCheck(vm);
        Assert.False(vm.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task BrowseFillsTheFolderAndCancelledBrowseKeepsIt() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        app.Picker.Result = MakeFolder("picked");
        vm.BrowseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(app.Picker.Result, vm.Folder);

        app.Picker.Result = null;
        vm.BrowseCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Path.Combine(_root.FullName, "picked"), vm.Folder);
    });

    [Fact]
    public Task ARecentFolderIsOfferedAndFillsTheFolder() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var old = MakeFolder("old");
        app.Recent.Add(old);
        using var vm = Create(app);

        Assert.True(vm.HasRecentFolders);
        Assert.Equal([old], vm.RecentFolders);
        vm.SelectedRecentFolder = old;
        Assert.Equal(old, vm.Folder);
    });

    [Fact]
    public Task StartFailuresAreShownAndNothingOpens() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        vm.Folder = MakeFolder("p");
        WaitForCheck(vm);
        vm.Prompt = "go";

        app.Sessions.StartFailure = new SessionLimitExceededException(3);
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("3 sessions", vm.ErrorText, StringComparison.Ordinal);

        app.Sessions.StartFailure = new RuntimeStartException("The copilot CLI was not found.");
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("The copilot CLI was not found.", vm.ErrorText);

        app.Sessions.StartFailure = new NotSupportedException("This runtime does not support choosing a model.");
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("This runtime does not support choosing a model.", vm.ErrorText);
        Assert.Null(app.Get<INavigator>().CurrentSession);
        Assert.Empty(app.Recent.Load());
        Assert.False(vm.IsStarting);
    });

    [Fact]
    public Task TheFallbackNoticeAppearsWhenTheSquadAgentWasNotOffered() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        app.Sessions.OnStart = request => FakeSessionManager.Info(
            SessionId.New(),
            workingDirectory: request.WorkingDirectory,
            prompt: request.Prompt,
            agent: AgentResolution.From("squad", null));
        using var vm = Create(app);
        vm.Folder = MakeFolder("team", squad: true);
        WaitForCheck(vm);
        vm.Prompt = "go";
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var detail = window.GetVisualDescendants().OfType<SessionDetailView>().Single();
            var notice = (SessionDetailViewModel)detail.DataContext!;
            Assert.Contains("'squad' agent was not available", notice.FallbackNotice, StringComparison.Ordinal);
            Assert.True(detail.FindControl<Border>("FallbackNotice")!.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task NoNoticeWhenTheRequestedAgentIsUsed() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var id = SessionId.New();
        app.Sessions.Seed(FakeSessionManager.Info(id, agent: AgentResolution.From("squad", "squad")));
        var factory = app.Get<SessionDetailViewModelFactory>();
        using var vm = factory.Create(id);
        Assert.Null(vm.FallbackNotice);
    });

    [Fact]
    public Task NewSessionButtonOpensTheScreenAndCancelReturns() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "NewSessionButton").Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();

            var view = window.GetVisualDescendants().OfType<NewSessionView>().Single();
            Assert.True(view.FindControl<TextBox>("PromptBox")!.AcceptsReturn);
            var model = view.FindControl<TextBox>("ModelBox")!;
            Assert.True(model.IsReadOnly);
            Assert.Equal(NewSessionViewModel.ModelNotSupportedText, AutomationProperties.GetHelpText(model));
            Assert.Equal(NewSessionViewModel.ModelNotSupportedText, view.FindControl<TextBlock>("ModelInfo")!.Text);
            Assert.Empty(window.GetVisualDescendants().OfType<SessionsView>());

            ((NewSessionViewModel)view.DataContext!).CancelCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(window.GetVisualDescendants().OfType<NewSessionView>());
            Assert.Single(window.GetVisualDescendants().OfType<SessionsView>());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task CoresDetectorStopsAtTheRepositoryRootAndFindsTheAgentFileMarker() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        var outer = MakeFolder("outer", squad: true);
        var repo = Path.Combine(outer, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var inner = Directory.CreateDirectory(Path.Combine(repo, "src")).FullName;

        vm.Folder = inner;
        WaitForCheck(vm);
        Assert.Contains("Plain git project", vm.ProjectText, StringComparison.Ordinal);

        Directory.CreateDirectory(Path.Combine(repo, ".squad"));
        vm.Folder = "";
        vm.Folder = inner;
        WaitForCheck(vm);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);

        var viaAgentFile = MakeFolder("agentfile");
        Directory.CreateDirectory(Path.Combine(viaAgentFile, ".github", "agents"));
        File.WriteAllText(Path.Combine(viaAgentFile, ".github", "agents", "squad.agent.md"), "x");
        vm.Folder = viaAgentFile;
        WaitForCheck(vm);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
    });

    [Fact]
    public Task TheFolderIsCheckedOffTheUiThreadAndStartWaitsForTheResult() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        using var vm = Create(app);
        vm.Prompt = "go";
        var folder = MakeFolder("slow", squad: true);

        vm.Folder = folder;
        PumpUntil(() => detector.Calls.Count == 1);
        var call = detector.Calls.Single();
        Assert.False(call.OnUiThread);
        Assert.Equal(folder, call.Request.ChosenFolder);
        Assert.True(vm.IsChecking);
        Assert.Equal("Checking the folder…", vm.ProjectText);
        Assert.False(vm.StartCommand.CanExecute(null));

        call.Complete(ControlledProjectDetector.Squad(folder));
        WaitForCheck(vm);
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
        Assert.True(vm.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task ANewerFolderCancelsTheOlderCheckAndOnlyTheNewestResultIsShown() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        using var vm = Create(app);
        var first = MakeFolder("first", squad: true);
        var second = MakeFolder("second");

        vm.Folder = first;
        PumpUntil(() => detector.Calls.Count == 1);
        vm.Folder = second;
        PumpUntil(() => detector.Calls.Count == 2);
        var older = detector.Calls.Single(c => c.Request.ChosenFolder == first);
        var newer = detector.Calls.Single(c => c.Request.ChosenFolder == second);
        Assert.True(older.Token.IsCancellationRequested);
        Assert.False(newer.Token.IsCancellationRequested);

        newer.Complete(ControlledProjectDetector.Plain(second));
        WaitForCheck(vm);
        Assert.Contains("Plain folder", vm.ProjectText, StringComparison.Ordinal);

        // A late result for the older folder never replaces the newer one. Wait until the older
        // check has ended (not a fixed sleep), so the assertion always runs after the late result.
        Assert.Equal(1, vm.FinishedChecks);
        older.Complete(ControlledProjectDetector.Squad(first));
        PumpUntil(() => vm.FinishedChecks == 2);
        Assert.Contains("Plain folder", vm.ProjectText, StringComparison.Ordinal);
        Assert.Contains("automatic", vm.AgentText, StringComparison.Ordinal);
    });

    [Fact]
    public Task ClosingTheScreenCancelsTheCheckAndALateResultLeavesItAlone() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        var vm = Create(app);
        vm.Prompt = "go";
        vm.Folder = MakeFolder("closing", squad: true);
        PumpUntil(() => detector.Calls.Count == 1);

        vm.Dispose();
        Assert.True(detector.Calls.Single().Token.IsCancellationRequested);

        // The result arrives after the screen closed: the closed screen is not updated.
        detector.Calls.Single().Complete(ControlledProjectDetector.Squad(vm.Folder));
        PumpUntil(() => vm.FinishedChecks == 1);
        Assert.Equal("Checking the folder…", vm.ProjectText);
        Assert.True(vm.IsChecking);
        Assert.False(vm.StartCommand.CanExecute(null));
    });

    public static TheoryData<string> UnexpectedDetectorErrors => ["invalid-operation", "foreign-cancellation"];

    private static Exception UnexpectedDetectorError(string kind) => kind switch
    {
        "invalid-operation" => new InvalidOperationException("detector bug"),

        // A cancellation that is not this check's own: its token was never cancelled.
        "foreign-cancellation" => new OperationCanceledException(new CancellationToken(canceled: true)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    [Theory]
    [MemberData(nameof(UnexpectedDetectorErrors))]
    public Task AnUnexpectedDetectorErrorEndsTheCheckAsUnreadableAndStartStaysDisabled(string kind) => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        using var vm = Create(app);
        vm.Prompt = "go";
        vm.Folder = MakeFolder("broken", squad: true);
        PumpUntil(() => detector.Calls.Count == 1);

        detector.Calls.Single().Fail(UnexpectedDetectorError(kind));
        PumpUntil(() => vm.FinishedChecks == 1);
        Assert.False(vm.IsChecking);
        Assert.Equal("That folder could not be read.", vm.ProjectText);
        Assert.False(vm.StartCommand.CanExecute(null));
    });

    [Theory]
    [MemberData(nameof(UnexpectedDetectorErrors))]
    public Task AFolderChangeAfterAnUnexpectedDetectorErrorStillWorks(string kind) => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        using var vm = Create(app);
        vm.Prompt = "go";
        vm.Folder = MakeFolder("broken", squad: true);
        PumpUntil(() => detector.Calls.Count == 1);
        detector.Calls.Single().Fail(UnexpectedDetectorError(kind));
        PumpUntil(() => vm.FinishedChecks == 1);

        var next = MakeFolder("next");
        vm.Folder = next;
        PumpUntil(() => detector.Calls.Count == 2);
        Assert.True(vm.IsChecking);
        detector.Calls[1].Complete(ControlledProjectDetector.Plain(next));
        WaitForCheck(vm);
        Assert.Contains("Plain folder", vm.ProjectText, StringComparison.Ordinal);
        Assert.True(vm.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task AFolderThatCannotBeReadIsShownAndCannotStart() => headless.RunAsync(() =>
    {
        var detector = new ControlledProjectDetector();
        using var app = WithDetector(detector);
        using var vm = Create(app);
        vm.Prompt = "go";
        vm.Folder = MakeFolder("locked");
        PumpUntil(() => detector.Calls.Count == 1);

        detector.Calls.Single().Fail(new UnauthorizedAccessException("denied"));
        WaitForCheck(vm);
        Assert.Equal("That folder could not be read.", vm.ProjectText);
        Assert.False(vm.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task WhatTheDetectorIgnoredIsShown() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        var folder = MakeFolder("badfile", git: true);
        File.WriteAllText(Path.Combine(folder, ".squad-workbench.json"), "{ not json");

        vm.Folder = folder;
        WaitForCheck(vm);
        Assert.Contains(".squad-workbench.json", vm.WarningText, StringComparison.Ordinal);
    });

    [Fact]
    public Task TheModelIsReadOnlyAndNeverSentWhenTheRuntimeCannotChooseOne() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        Assert.False(app.Get<RuntimeCapabilities>().ModelSelection);
        using var vm = Create(app);
        Assert.False(vm.CanChooseModel);
        Assert.True(vm.IsModelReadOnly);

        var folder = MakeFolder("modelfile", git: true);
        File.WriteAllText(Path.Combine(folder, ".squad-workbench.json"), """{ "model": "gpt-from-file" }""");
        vm.Folder = folder;
        WaitForCheck(vm);
        Assert.StartsWith(NewSessionViewModel.ModelNotSupportedText, vm.ModelText, StringComparison.Ordinal);
        Assert.Contains("is not used", vm.ModelText, StringComparison.Ordinal);

        // Even a value forced into the field is not sent: the session manager would refuse it.
        vm.Model = "gpt-typed";
        vm.Prompt = "go";
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(Assert.Single(app.Sessions.Started).Model);
    });

    [Fact]
    public Task TheModelCanBeChosenWhenTheRuntimeSupportsIt() => headless.RunAsync(() =>
    {
        using var app = WithModelSelection();
        using var vm = Create(app);
        Assert.True(vm.CanChooseModel);
        Assert.False(vm.IsModelReadOnly);

        var folder = MakeFolder("models", git: true);
        File.WriteAllText(Path.Combine(folder, ".squad-workbench.json"), """{ "model": "gpt-from-file" }""");
        vm.Folder = folder;
        WaitForCheck(vm);
        vm.Prompt = "go";
        Assert.Contains("'gpt-from-file', set by the project's", vm.ModelText, StringComparison.Ordinal);

        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("gpt-from-file", app.Sessions.Started[0].Model);

        app.Get<INavigator>().Show(AppPage.Sessions);
        vm.Model = "gpt-typed";
        Assert.Equal("Model: the session will request 'gpt-typed'.", vm.ModelText);
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("gpt-typed", app.Sessions.Started[1].Model);

        vm.Model = "not a name";
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, app.Sessions.Started.Count);
        Assert.Contains("model name cannot be used", vm.ErrorText, StringComparison.Ordinal);
        Assert.DoesNotContain("not a name", vm.ErrorText, StringComparison.Ordinal);

        var window = new MainWindow { DataContext = app.Get<MainWindowViewModel>() };
        window.Show();
        try
        {
            app.Get<INavigator>().ShowNewSession();
            Dispatcher.UIThread.RunJobs();
            var view = window.GetVisualDescendants().OfType<NewSessionView>().Single();
            Assert.False(view.FindControl<TextBox>("ModelBox")!.IsReadOnly);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void TheAppCompositionUsesCoresDetectorAndKeepsRecentFoldersUnderUserData()
    {
        using var root = new SettingsTestRoot();
        using var host = AppHost.Build(HostOperatingSystem.MacOS, services => services.AddSingleton<IUserDirectories>(root.Directories));

        Assert.Equal("Workbench.Core.SquadContext.ProjectDetector", host.Services.GetRequiredService<IProjectDetector>().GetType().FullName);
        var recent = Assert.IsType<RecentFoldersStore>(host.Services.GetRequiredService<IRecentFolders>());
        Assert.Equal(Path.Combine(root.Directories.Data, RecentFoldersStore.FileName), recent.FilePath);
        Assert.False(host.Services.GetRequiredService<RuntimeCapabilities>().ModelSelection);
    }

    [Fact]
    public void RecentFoldersAreNewestFirstWithoutRepeatsBoundedAndSurviveADamagedFile()
    {
        using var root = new SettingsTestRoot();
        var store = new RecentFoldersStore(root.Directories);
        Assert.Empty(store.Load());

        for (var i = 0; i < RecentFoldersStore.Capacity + 3; i++)
        {
            store.Add($"/work/p{i}");
        }

        store.Add("/work/p5");
        var list = new RecentFoldersStore(root.Directories).Load();
        Assert.Equal(RecentFoldersStore.Capacity, list.Count);
        Assert.Equal("/work/p5", list[0]);
        Assert.Single(list, "/work/p5");
        Assert.True(File.Exists(Path.Combine(root.Directories.Data, RecentFoldersStore.FileName)));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store.FilePath));
        }

        File.WriteAllText(store.FilePath, "{ not json");
        Assert.Empty(store.Load());

        File.WriteAllText(store.FilePath, "[\"" + new string('a', RecentFoldersStore.MaxFileBytes) + "\"]");
        Assert.Empty(store.Load());
    }

    [Fact]
    public void ARecentFoldersFileThatCannotBeReadIsAnEmptyList()
    {
        using var root = new SettingsTestRoot();
        var store = new RecentFoldersStore(root.Directories);
        store.Add("/work/a");
        Assert.Equal(["/work/a"], store.Load());

        // Held open with no sharing: the read fails with an IOException on every OS.
        using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(store.Load());
        }

        Assert.Equal(["/work/a"], store.Load());
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        // No permissions: the read fails with an UnauthorizedAccessException. A superuser can read
        // the file anyway, so this half runs only where the denial actually happens.
        File.SetUnixFileMode(store.FilePath, UnixFileMode.None);
        try
        {
            if (ReadIsDenied(store.FilePath))
            {
                Assert.Empty(store.Load());
            }
        }
        finally
        {
            File.SetUnixFileMode(store.FilePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private static bool ReadIsDenied(string path)
    {
        try
        {
            File.ReadAllBytes(path);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }
}

/// <summary>
/// A project detector whose results a test hands out by hand, recording where each call ran and the
/// token it was given. It never completes on cancellation, so a test can deliver a stale result.
/// </summary>
internal sealed class ControlledProjectDetector : IProjectDetector
{
    private readonly ConcurrentQueue<Call> _calls = new();

    public IReadOnlyList<Call> Calls => [.. _calls];

    public static ProjectDetection Plain(string folder) =>
        new(new ProjectInfo(folder, null, ProjectKind.Plain, null), new AgentSelection(null, SelectionSource.Default, null, SelectionSource.Default, []));

    public static ProjectDetection Squad(string folder) =>
        new(
            new ProjectInfo(folder, null, ProjectKind.Squad, folder),
            new AgentSelection(AgentSelection.SquadAgent, SelectionSource.SquadDetected, null, SelectionSource.Default, []));

    public Task<ProjectDetection> DetectAsync(ProjectDetectionRequest request, CancellationToken ct)
    {
        var call = new Call(request, Dispatcher.UIThread.CheckAccess(), ct);
        _calls.Enqueue(call);

        // Deliberately ignores the token after recording it: a late result must still be dropped.
        return call.Result;
    }

    internal sealed class Call(ProjectDetectionRequest request, bool onUiThread, CancellationToken token)
    {
        private readonly TaskCompletionSource<ProjectDetection> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ProjectDetectionRequest Request { get; } = request;

        public CancellationToken Token { get; } = token;

        public bool OnUiThread { get; } = onUiThread;

        public Task<ProjectDetection> Result => _result.Task;

        public void Complete(ProjectDetection detection) => _result.SetResult(detection);

        public void Fail(Exception exception) => _result.SetException(exception);
    }
}

using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Services;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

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

    [Fact]
    public Task StartingUsesTheChosenFolderAndPromptThenOpensTheSession() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        var folder = MakeFolder("plain");
        using var vm = Create(app);
        vm.Folder = folder;
        vm.Prompt = "line one\nline two";

        Assert.True(vm.StartCommand.CanExecute(null));
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var request = Assert.Single(app.Sessions.Started);
        Assert.Equal(folder, request.WorkingDirectory);
        Assert.Equal("line one\nline two", request.Prompt);
        Assert.Null(request.Agent);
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
        Assert.Contains("Squad project", vm.ProjectText, StringComparison.Ordinal);
        Assert.Contains("'squad'", vm.AgentText, StringComparison.Ordinal);
        Assert.Empty(app.Sessions.Started);

        vm.Folder = MakeFolder("repo", git: true);
        Assert.Contains("Plain git project", vm.ProjectText, StringComparison.Ordinal);
        Assert.Contains("automatic", vm.AgentText, StringComparison.Ordinal);

        vm.Folder = Path.Combine(_root.FullName, "missing");
        Assert.Contains("does not exist", vm.ProjectText, StringComparison.Ordinal);
    });

    [Fact]
    public Task ASquadProjectRequestsTheSquadAgentAndAnExplicitAgentWins() => headless.RunAsync(() =>
    {
        using var app = new TestAppHost();
        using var vm = Create(app);
        vm.Folder = MakeFolder("team", squad: true);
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
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.Prompt = "   ";
        Assert.False(vm.StartCommand.CanExecute(null));

        vm.Prompt = "work";
        Assert.True(vm.StartCommand.CanExecute(null));

        vm.Folder = Path.Combine(_root.FullName, "nope");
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
        vm.Prompt = "go";

        app.Sessions.StartFailure = new SessionLimitExceededException(3);
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("3 sessions", vm.ErrorText, StringComparison.Ordinal);

        app.Sessions.StartFailure = new RuntimeStartException("The copilot CLI was not found.");
        vm.StartCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("The copilot CLI was not found.", vm.ErrorText);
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
            Assert.True(view.FindControl<TextBox>("ModelBox")!.IsReadOnly);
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
    public void InspectorStopsAtTheRepositoryRoot()
    {
        var inspector = new FolderProjectInspector();
        var outer = MakeFolder("outer", squad: true);
        var repo = Path.Combine(outer, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var inner = Directory.CreateDirectory(Path.Combine(repo, "src")).FullName;

        Assert.False(inspector.Inspect(inner).IsSquadProject);
        Assert.True(inspector.Inspect(inner).IsGitRepository);

        Directory.CreateDirectory(Path.Combine(repo, ".squad"));
        Assert.True(inspector.Inspect(inner).IsSquadProject);

        var viaAgentFile = MakeFolder("agentfile");
        Directory.CreateDirectory(Path.Combine(viaAgentFile, ".github", "agents"));
        File.WriteAllText(Path.Combine(viaAgentFile, ".github", "agents", "squad.agent.md"), "x");
        Assert.True(inspector.Inspect(viaAgentFile).IsSquadProject);
        Assert.False(inspector.Inspect(Path.Combine(_root.FullName, "none")).Exists);
    }

    [Fact]
    public void RecentFoldersAreNewestFirstWithoutRepeatsBoundedAndSurviveADamagedFile()
    {
        var path = Path.Combine(_root.FullName, "recent.json");
        var store = new JsonRecentFolders(path);
        Assert.Empty(store.Load());

        for (var i = 0; i < JsonRecentFolders.Capacity + 3; i++)
        {
            store.Add($"/work/p{i}");
        }

        store.Add("/work/p5");
        var list = new JsonRecentFolders(path).Load();
        Assert.Equal(JsonRecentFolders.Capacity, list.Count);
        Assert.Equal("/work/p5", list[0]);
        Assert.Single(list, "/work/p5");

        File.WriteAllText(path, "{ not json");
        Assert.Empty(store.Load());
    }
}

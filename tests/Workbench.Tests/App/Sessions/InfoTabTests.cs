using System.Globalization;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Workbench.App.Composition;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-059 acceptance: the Info tab shows where the session runs and as what, the git context for a
/// clone and for a worktree, says plainly when the folder is not a repository, and shows every
/// value as escaped plain text (SEC-10).
/// </summary>
[Trait("Category", "WB-059")]
public sealed class InfoTabTests(HeadlessSetup headless)
{
    private static readonly bool[] Linked = [false, true];

    private static readonly DateTimeOffset Started = new(2026, 12, 19, 14, 30, 5, TimeSpan.Zero);

    private static readonly RuntimeCapabilities Capabilities = new()
    {
        Approvals = true,
        VerifiedPermissionKinds = new HashSet<PermissionKind> { PermissionKind.Url, PermissionKind.Shell },
        LiteralCommand = true,
        MemberAttribution = MemberAttribution.Partial,
    };

    private sealed class Rig
    {
        public ManualUiDispatcher Ui { get; } = new();

        public FakeGitContextReader Git { get; } = new();

        public RecordingFolderLauncher Launcher { get; } = new();

        public ErrorSurface Errors { get; } = new();

        public InfoTabViewModel Create() =>
            new(Git, new SessionRuntimeDescription("Copilot <SDK>", Capabilities), Launcher, Errors, Ui);

        /// <summary>Lets the git read finish and applies its result on the (test) UI thread.</summary>
        public void Settle(InfoTabViewModel vm)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!vm.GitLoad.IsCompleted && DateTime.UtcNow < deadline)
            {
                Ui.Drain();
                Thread.Sleep(5);
            }

            Ui.Drain();
            Assert.True(vm.GitLoad.IsCompleted, "the git read did not finish");
        }
    }

    private static SessionInfo Info(string workingDirectory = "/work/project", AgentResolution? agent = null, string? journal = "/data/journal/s.jsonl", string? model = null) =>
        FakeSessionManager.Info(SessionId.New(), workingDirectory: workingDirectory, agent: agent, createdAt: Started) with { JournalPath = journal, Model = model };

    [Fact]
    public void TheSessionFieldsAreShown()
    {
        var rig = new Rig();
        var vm = rig.Create();

        vm.Update(Info(agent: AgentResolution.From("squad", "squad"), journal: "/data/journal/abc.jsonl"));
        rig.Settle(vm);

        Assert.Equal("/work/project", vm.WorkingDirectory);
        Assert.Equal("squad", vm.RequestedAgent);
        Assert.Equal("squad", vm.EffectiveAgent);
        Assert.Equal("The runtime's default (this runtime does not support choosing a model)", vm.Model);
        Assert.Equal(Started.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture), vm.StartedAt);
        Assert.Equal("/data/journal/abc.jsonl", vm.JournalPath);
        Assert.Equal("Copilot <SDK>", vm.RuntimeName);
        Assert.Contains(vm.Capabilities, row => row is { Name: "Approvals", Value: "Yes" });
        Assert.Contains(vm.Capabilities, row => row is { Name: "Verified approval kinds", Value: "Shell, Url" });
        Assert.Contains(vm.Capabilities, row => row is { Name: "Model choice", Value: "No" });
        Assert.Contains(vm.Capabilities, row => row.Name == "Team member attribution" && row.Value.StartsWith("Partial", StringComparison.Ordinal));
        Assert.Equal(["/work/project"], rig.Git.Asked);
    }

    [Fact]
    public void AnAgentThatFellBackShowsBothNamesAndAnUnknownAgentSaysSo()
    {
        var rig = new Rig();
        var vm = rig.Create();

        vm.Update(Info());
        Assert.Equal(InfoTabViewModel.NotKnownYet, vm.RequestedAgent);
        Assert.Equal(InfoTabViewModel.NotKnownYet, vm.EffectiveAgent);

        vm.Update(Info(agent: AgentResolution.From("squad", null), model: "gpt-5"));
        Assert.Equal("squad", vm.RequestedAgent);
        Assert.Equal("Not reported by the runtime", vm.EffectiveAgent);
        Assert.Equal("gpt-5", vm.Model);

        vm.Update(Info(agent: AgentResolution.From(null, "copilot")));
        Assert.Equal("None (the runtime's default)", vm.RequestedAgent);
        Assert.Equal("copilot", vm.EffectiveAgent);
        rig.Settle(vm);

        // The git context is read once, for the first update.
        Assert.Single(rig.Git.Asked);
    }

    [Fact]
    public void ACloneShowsItsRepositoryBranchAndRemoteAndNoWorktreeRow()
    {
        var rig = new Rig();
        rig.Git.Result = new GitContext("/repo", "/repo", false, "main", null, "origin", "https://github.com/o/r.git", null);
        var vm = rig.Create();

        vm.Update(Info("/repo/src"));
        Assert.True(vm.IsReadingGit);
        Assert.Equal(InfoTabViewModel.ReadingGitText, vm.GitStatusText);
        rig.Settle(vm);

        Assert.False(vm.IsReadingGit);
        Assert.True(vm.IsRepository);
        Assert.Null(vm.GitStatusText);
        Assert.Equal("/repo", vm.Repository);
        Assert.Null(vm.Worktree);
        Assert.Equal("main", vm.Branch);
        Assert.Equal("origin: https://github.com/o/r.git", vm.Remote);
        Assert.Null(vm.GitProblem);
    }

    [Fact]
    public void AWorktreeShowsTheMainRepositoryAndItsOwnFolder()
    {
        var rig = new Rig();
        rig.Git.Result = new GitContext("/wt/feature", "/repo", true, "feature", null, null, null, null);
        var vm = rig.Create();

        vm.Update(Info("/wt/feature"));
        rig.Settle(vm);

        Assert.Equal("/repo", vm.Repository);
        Assert.Equal("/wt/feature", vm.Worktree);
        Assert.Equal("feature", vm.Branch);
        Assert.Equal("None", vm.Remote);
    }

    /// <summary>
    /// A git read that throws ends the read: the tab stops saying it is reading, shows no
    /// repository rows, and reports a fixed problem that does not carry the exception's text.
    /// </summary>
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(ArgumentException))]
    public void AGitReadThatThrowsIsReportedAndEndsTheRead(Type exceptionType)
    {
        const string Detail = "/secret/detail <b>x</b>";
        var rig = new Rig();
        rig.Git.Throws = (Exception)Activator.CreateInstance(exceptionType, Detail)!;
        var vm = rig.Create();

        vm.Update(Info("/repo"));
        rig.Settle(vm);

        Assert.True(vm.GitLoad.IsCompletedSuccessfully, "the git read faulted instead of reporting the problem");
        Assert.False(vm.IsReadingGit);
        Assert.NotEqual(InfoTabViewModel.ReadingGitText, vm.GitStatusText);
        Assert.False(vm.IsRepository);
        Assert.Null(vm.Repository);
        Assert.Null(vm.Branch);
        Assert.Equal("The git context could not be read.", vm.GitProblem);
        Assert.DoesNotContain("secret", vm.GitProblem, StringComparison.Ordinal);
    }

    [Fact]
    public void ADetachedHeadSaysSo()
    {
        var rig = new Rig();
        rig.Git.Result = new GitContext("/repo", "/repo", false, null, "0123456789ab", null, null, null);
        var vm = rig.Create();

        vm.Update(Info("/repo"));
        rig.Settle(vm);

        Assert.Equal("Detached at 0123456789ab", vm.Branch);
    }

    [Fact]
    public Task AFolderThatIsNotARepositoryShowsThatPlainly() => headless.RunAsync(() =>
    {
        var rig = new Rig();
        var vm = rig.Create();
        vm.Update(Info("/plain"));
        rig.Settle(vm);

        Assert.False(vm.IsRepository);
        Assert.Equal(InfoTabViewModel.NotARepositoryText, vm.GitStatusText);

        var window = Show(vm);
        try
        {
            var status = Named<TextBlock>(window, "GitStatus");
            Assert.True(status.IsEffectivelyVisible);
            Assert.Equal("This folder is not in a git repository.", status.Text);
            Assert.False(Named<Grid>(window, "GitDetails").IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TheRepositoryRowsAreShownAndTheWorktreeRowOnlyForAWorktree() => headless.RunAsync(() =>
    {
        foreach (var linked in Linked)
        {
            var rig = new Rig();
            rig.Git.Result = new GitContext("/wt", linked ? "/repo" : "/wt", linked, "main", null, "origin", "https://h/r", null);
            var vm = rig.Create();
            vm.Update(Info("/wt"));
            rig.Settle(vm);

            var window = Show(vm);
            try
            {
                Assert.True(Named<Grid>(window, "GitDetails").IsEffectivelyVisible);
                Assert.False(Named<TextBlock>(window, "GitStatus").IsVisible);
                Assert.Equal("main", Named<SelectableTextBlock>(window, "Branch").Text);
                Assert.Equal(linked ? "/repo" : "/wt", Named<SelectableTextBlock>(window, "Repository").Text);
                Assert.Equal(linked, Named<SelectableTextBlock>(window, "Worktree").IsVisible);
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    [Trait("Security", "SEC-10")]
    public Task RepositoryAndSessionTextIsEscapedAndShownLiterally() => headless.RunAsync(() =>
    {
        const string Branch = "<b>bold</b>\u202Eevil{Binding Foo}";
        const string Folder = "/work/[red]x[/red]\nline";
        var rig = new Rig();
        rig.Git.Result = new GitContext(Folder, Folder, false, Branch, null, "origin\u200B", "https://h/**x**", "trouble\u0007");
        var vm = rig.Create();
        vm.Update(Info(Folder, agent: AgentResolution.From("a\u202Eb", "c\td")));
        rig.Settle(vm);

        Assert.Equal(ApprovalText.MakeVisible(Branch), vm.Branch);
        Assert.Contains("\\u{202E}", vm.Branch, StringComparison.Ordinal);
        Assert.Equal(ApprovalText.MakeVisible(Folder), vm.WorkingDirectory);
        Assert.Equal(ApprovalText.MakeVisible(Folder), vm.Repository);
        Assert.Equal("a\\u{202E}b", vm.RequestedAgent);
        Assert.Equal("c\\td", vm.EffectiveAgent);
        Assert.Equal("origin\\u{200B}: https://h/**x**", vm.Remote);
        Assert.Equal(ApprovalText.MakeVisible("trouble\u0007"), vm.GitProblem);

        var window = Show(vm);
        try
        {
            var branch = Named<SelectableTextBlock>(window, "Branch");
            Assert.Equal(vm.Branch, branch.Text);
            Assert.True(branch.Inlines is null || branch.Inlines.Count == 0, "text was turned into inlines");
            var all = window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.Text is not null).ToList();
            Assert.DoesNotContain(all, block => block.Text!.Contains('\u202E', StringComparison.Ordinal));
            Assert.DoesNotContain(all, block => block.Text!.Contains('\n', StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public async Task OpenJournalFolderOpensTheFolderThatHoldsTheJournal()
    {
        var folder = Directory.CreateTempSubdirectory("wb-journal-").FullName;
        try
        {
            var rig = new Rig();
            var vm = rig.Create();
            vm.Update(Info(journal: Path.Combine(folder, "s.jsonl")));

            Assert.True(vm.OpenJournalFolderCommand.CanExecute(null));
            await vm.OpenJournalFolderCommand.ExecuteAsync(null);

            Assert.Equal([new DirectoryInfo(folder).FullName], rig.Launcher.Launched);
            Assert.False(rig.Errors.HasError);

            rig.Launcher.Result = false;
            await vm.OpenJournalFolderCommand.ExecuteAsync(null);
            Assert.StartsWith(InfoTabViewModel.JournalFolderNotOpenedPrefix, rig.Errors.Message, StringComparison.Ordinal);
            Assert.False(rig.Errors.IsInformational);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AJournalFolderThatDoesNotExistIsReportedAndNotOpened()
    {
        var rig = new Rig();
        var vm = rig.Create();
        var missing = Path.Combine(Path.GetTempPath(), "wb-missing-" + Guid.NewGuid().ToString("N"));
        vm.Update(Info(journal: Path.Combine(missing, "s.jsonl")));

        await vm.OpenJournalFolderCommand.ExecuteAsync(null);

        Assert.Empty(rig.Launcher.Launched);
        Assert.StartsWith(InfoTabViewModel.JournalFolderMissingPrefix, rig.Errors.Message, StringComparison.Ordinal);
        Assert.True(rig.Errors.IsInformational);
    }

    [Fact]
    public void WithoutAJournalPathTheActionIsDisabled()
    {
        var rig = new Rig();
        var vm = rig.Create();

        Assert.False(vm.OpenJournalFolderCommand.CanExecute(null));
        vm.Update(Info(journal: null));
        Assert.False(vm.OpenJournalFolderCommand.CanExecute(null));
        Assert.Equal("Not known", vm.JournalPath);
    }

    [Fact]
    public Task TheSessionDetailScreenHostsTheInfoTab() => headless.RunAsync(() =>
    {
        var id = SessionId.New();
        var manager = new FakeSessionManager();
        manager.Seed(FakeSessionManager.Info(id, workingDirectory: "/work/hosted") with { JournalPath = "/j/x.jsonl" });
        var rig = new Rig();
        var time = new Workbench.Tests.Fakes.ManualTimeProvider();
        using var feed = new SessionFeed(manager, rig.Ui, time);
        var navigator = new Navigator();
        var broker = new ApprovalBroker();
        using var list = new NeedsYouList(manager, broker);
        using var needsYou = new Workbench.App.Approvals.NeedsYouFeed(list, broker, manager, navigator, rig.Ui);
        var info = rig.Create();
        using var detail = new SessionDetailViewModel(id, feed, manager, navigator, rig.Ui, needsYou, info, SquadTabs.For(rig.Ui));
        for (var i = 0; i < 200; i++)
        {
            time.Advance(SessionFeed.DefaultInterval);
            rig.Ui.Drain();
        }

        rig.Settle(info);

        Assert.Same(info, detail.Info);
        Assert.Equal("/work/hosted", info.WorkingDirectory);
        Assert.Equal("/j/x.jsonl", info.JournalPath);

        var window = new Window { Width = 900, Height = 700, Content = new SessionDetailView { DataContext = detail } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var tabs = Named<TabControl>(window, "Tabs");
            tabs.SelectedItem = Named<TabItem>(window, "InfoTab");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("/work/hosted", Named<SelectableTextBlock>(window, "WorkingDirectory").Text);
            Assert.Equal(InfoTabViewModel.NotARepositoryText, Named<TextBlock>(window, "GitStatus").Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void TheAppHostDescribesTheRuntimeItRunsSessionsOnAndReadsGitWithoutAProcess()
    {
        using var host = new TestAppHost();
        var services = host.Host.Services;

        var description = services.GetRequiredService<SessionRuntimeDescription>();
        var runtime = services.GetRequiredService<ISessionRuntime>();

        Assert.Equal(AppHost.CopilotRuntimeName, description.Name);
        Assert.Equal(runtime.Capabilities, description.Capabilities);
        Assert.Equal("GitContextReader", services.GetRequiredService<IGitContextReader>().GetType().Name);
        Assert.NotNull(services.GetRequiredService<SessionDetailViewModelFactory>());
    }

    private static Window Show(InfoTabViewModel vm)
    {
        var window = new Window { Width = 900, Height = 700, Content = new InfoTabView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");
}

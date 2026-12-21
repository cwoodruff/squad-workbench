using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.ViewModels.Squad;
using Workbench.App.Views;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;
using Workbench.Tests.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-057 (FR-18): the Squad tab shows the hosts from <c>clients</c> in the project's own config.json,
/// read through <see cref="ISquadClientsReader"/> (#57 ruling, decisions 1b and 1g as amended), and
/// warns, with the Squad command that adds Copilot, when <c>clients</c> exists and leaves Copilot out.
/// An absent <c>clients</c> key gives no warning. For a linked team the hosts still come from the
/// project, whether or not the team was followed. Host names are untrusted text (SEC-10).
/// </summary>
[Trait("Category", "WB-057")]
public sealed class SquadHostsTests(HeadlessSetup headless) : IDisposable
{
    private static readonly string ConfigFixtures = RepositoryLayout.PathOf("tests", "fixtures", "squad", "config");

    private readonly SquadTree _tree = new();

    public void Dispose() => _tree.Dispose();

    // ---- The rule: warn only when clients exists and leaves out Copilot ----

    public static TheoryData<string[]?, bool> Rule => new()
    {
        { null, false },
        { [], true },
        { ["claude"], true },
        { ["claude", "cursor"], true },
        { ["copilot"], false },
        { ["claude", "copilot"], false },
        { ["Copilot"], false },
    };

    [Theory]
    [MemberData(nameof(Rule))]
    public void TheWarningIsForAClientsListWithoutCopilotOnly(string[]? clients, bool warn) =>
        Assert.Equal(warn, SquadHosts.LacksCopilot(clients));

    [Fact]
    public void TheSuggestedCommandAddsTheCopilotClient() =>
        Assert.Equal("squad client add copilot", SquadHosts.AddCopilotCommand);

    // ---- Task 1 and the ACs, through the real config reader on fixture projects ----

    /// <summary>AC 1: a project configured only for another host shows the warning and the command.</summary>
    [Fact]
    public void AProjectConfiguredOnlyForAnotherHostShowsTheWarning()
    {
        _tree.WriteSquadFile("config.json", """{ "version": 1, "clients": ["claude"] }""");
        using var vm = Opened();

        Assert.Equal("claude", vm.HostsText);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
        Assert.Equal(SquadHosts.AddCopilotCommand, vm.AddCopilotCommand);
    }

    /// <summary>AC 2: a project whose config.json has no clients key shows no warning.</summary>
    [Fact]
    public void AProjectWithNoClientsKeyShowsNoWarning()
    {
        _tree.WriteSquadFile("config.json", """{ "version": 1, "defaultModel": "claude-sonnet-4.5" }""");
        using var vm = Opened();

        Assert.Equal(SquadHosts.NotSetText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
        Assert.Null(vm.AddCopilotCommand);
    }

    [Fact]
    public void AProjectWithNoConfigShowsNoWarning()
    {
        _tree.SquadDirectory();
        using var vm = Opened();

        Assert.Equal(SquadHosts.NotSetText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>The captured Squad fixtures that include Copilot (one with another host beside it) show their hosts and no warning.</summary>
    [Theory]
    [InlineData("clients.json", "copilot, claude")]
    [InlineData("default-copilot.json", "copilot")]
    public void ACapturedConfigThatIncludesCopilotShowsItsHostsAndNoWarning(string fixture, string hosts)
    {
        File.Copy(Path.Combine(ConfigFixtures, fixture), Path.Combine(_tree.SquadDirectory(), "config.json"));
        using var vm = Opened();

        Assert.Equal(hosts, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>
    /// Decision 1b note on #215: <c>"clients": null</c> reads as an empty list, not as an absent key.
    /// It names no host, so Copilot is not among them and the warning shows.
    /// </summary>
    [Theory]
    [InlineData("""{ "clients": [] }""")]
    [InlineData("""{ "clients": null }""")]
    public void AnEmptyOrNullClientsListShowsNoneAndTheWarning(string json)
    {
        _tree.WriteSquadFile("config.json", json);
        using var vm = Opened();

        Assert.Equal(SquadHosts.NoneText, vm.HostsText);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    }

    [Fact]
    public void AnUnreadableConfigShowsTheHostsAsUnknownAndNoWarning()
    {
        _tree.WriteSquadFile("config.json", "{ not json");
        using var vm = Opened();

        Assert.Equal(SquadTabViewModel.HostsUnknownText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    [Fact]
    public void AConfigReadThatThrowsShowsTheHostsAsUnknownAndNoWarning()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Throws = new IOException("boom");
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        Assert.Equal(SquadTabViewModel.HostsUnknownText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>Risk 13: the hosts are read on the load path, which waits for the tab to be opened.</summary>
    [Fact]
    public void NothingAboutHostsIsReadUntilTheTabIsOpened()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(ConfigStatus.Read, ["claude"]);
        using var vm = SquadTabs.For(ui, squad);
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);

        Assert.Equal(["detect"], squad.Calls);
        Assert.Empty(squad.Hosts.Projects);
        Assert.Equal(SquadTabViewModel.NotOpenedText, vm.HostsText);
        Assert.Null(vm.HostsWarning);

        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);
        Assert.Equal("/work/project", Assert.Single(squad.Hosts.Projects).WorkingDirectory);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    }

    // ---- #57 ruling: the hosts are the project's own, for a local and a linked team alike ----

    public static TheoryData<string> TeamKinds => ["local", "linked-followed", "linked-not-followed"];

    /// <summary>
    /// The hosts line reads <c>clients</c> from the project's own config through Core's real
    /// <see cref="ISquadClientsReader"/>, whether the team is local, linked and followed, or linked and
    /// not followed. The team's config disagrees (it has Copilot), so a hosts read from the team would
    /// show. The model summary still follows #250's resolution: the project's config for a local team,
    /// the team's for a followed one, and nothing for a team that was not followed.
    /// </summary>
    [Theory]
    [MemberData(nameof(TeamKinds))]
    [Trait("Security", "SEC-08")]
    public void TheHostsComeFromTheProjectsOwnConfig(string kind)
    {
        _tree.WriteSquadFile("config.json", """{ "version": 1, "defaultModel": "project-model", "clients": ["claude"] }""");
        var team = Directory.CreateDirectory(Path.Combine(_tree.Outside, "team", SquadRoot.SquadDirectoryName)).Parent!.FullName;
        File.WriteAllText(
            Path.Combine(team, SquadRoot.SquadDirectoryName, "config.json"),
            """{ "version": 1, "defaultModel": "team-model", "clients": ["copilot"] }""");
        var squad = new FakeSquad { MarkerDirectory = _tree.Project };
        squad.Resolution = kind switch
        {
            "local" => null,
            "linked-followed" => _ => new SquadRootResolution.Linked(FakeSquad.FollowedRoot(team), "Followed."),
            _ => _ => new SquadRootResolution.Linked(null, "Not followed."),
        };
        var ui = new ManualUiDispatcher();
        using var vm = RealReaders(ui, squad);
        Open(ui, vm);

        Assert.Equal("claude", vm.HostsText);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
        Assert.Equal(SquadHosts.AddCopilotCommand, vm.AddCopilotCommand);
        var defaultModel = vm.ModelSummary.SingleOrDefault(row => row.Name == "Default model")?.Value;
        Assert.Equal(kind switch { "local" => "project-model", "linked-followed" => "team-model", _ => null }, defaultModel);
        if (kind == "linked-not-followed")
        {
            // #250's rule still holds for the team: nothing of it, and none of the project's team files, is read.
            Assert.Equal(["detect", "resolve"], squad.Calls);
            Assert.Equal("Not followed.", vm.StatusText);
        }
    }

    /// <summary>The hosts reader is asked about the detected project itself, for every kind of team.</summary>
    [Theory]
    [MemberData(nameof(TeamKinds))]
    public void TheHostsReaderIsAskedAboutTheDetectedProject(string kind)
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Resolution = kind switch
        {
            "local" => null,
            "linked-followed" => _ => new SquadRootResolution.Linked(FakeSquad.FollowedRoot(_tree.Outside), "Followed."),
            _ => _ => new SquadRootResolution.Linked(null, "Not followed."),
        };
        squad.Hosts.Answer = new(ConfigStatus.Read, ["copilot"]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        var project = Assert.Single(squad.Hosts.Projects);
        Assert.Equal("/work/project", project.WorkingDirectory);
        Assert.Equal(ProjectKind.Squad, project.Kind);
        Assert.Equal(squad.MarkerDirectory, project.SquadMarkerDirectory);
        Assert.Equal("copilot", vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>
    /// Fail closed: when the root could not be resolved, nothing is read, the hosts included, so the
    /// tab's "nothing was read" holds. The hosts show as unknown, with no warning.
    /// </summary>
    [Fact]
    public void AResolverFailureReadsNoHostsAndShowsThemAsUnknown()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { ResolveThrows = new IOException("boom") };
        squad.Hosts.Answer = new(ConfigStatus.Read, ["claude"]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        Assert.Empty(squad.Hosts.Projects);
        Assert.Equal(SquadTabViewModel.RootUnreadableText, vm.StatusText);
        Assert.Equal(SquadTabViewModel.HostsUnknownText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>
    /// Fail closed: a hosts read that was refused or could not be parsed shows the hosts as unknown and
    /// no warning, even if it carried a list that would have warned.
    /// </summary>
    [Theory]
    [InlineData(ConfigStatus.Refused)]
    [InlineData(ConfigStatus.Unreadable)]
    public void ARefusedOrUnreadableHostsReadShowsUnknownAndNoWarning(ConfigStatus status)
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(status, ["claude"]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        Assert.Equal(SquadTabViewModel.HostsUnknownText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>An absent config shows "Not set" and no warning: only a Read status can warn.</summary>
    [Fact]
    public void AnAbsentConfigShowsNotSetAndNoWarning()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(ConfigStatus.Absent, []);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        Assert.Equal(SquadHosts.NotSetText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>Risk 13: disposing the tab before it was opened reads no hosts, even if it is opened afterwards.</summary>
    [Fact]
    public void DisposingTheTabReadsNoHosts()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        var vm = SquadTabs.For(ui, squad);
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);
        vm.Dispose();

        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);

        Assert.Empty(squad.Hosts.Projects);
        Assert.Equal(SquadTabViewModel.NotOpenedText, vm.HostsText);
    }

    /// <summary>
    /// A hosts read cancelled by closing the tab ends quietly: the line is left as it was, not turned
    /// into "unknown" as if the read had failed.
    /// </summary>
    [Fact]
    public void AHostsReadCancelledByClosingTheTabChangesNothing()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        squad.Hosts.With = (_, ct) =>
        {
            called.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct).ContinueWith<SquadClients>(_ => throw new OperationCanceledException(ct), TaskScheduler.Default);
        };
        var vm = SquadTabs.For(ui, squad);
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);
        vm.IsOpen = true;
        ui.RunUntil(called.Task);

        vm.Dispose();
        SquadTabs.Settle(ui, vm.Loading);

        Assert.Equal(SquadTabViewModel.NotOpenedText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>
    /// The hosts read is given the load's token, for every kind of team: it can be cancelled while the
    /// tab is open, and disposing the tab cancels it. The token is checked straight after Dispose, so a
    /// read given <see cref="CancellationToken.None"/> or a token nothing cancels fails at once rather
    /// than at a hang guard. A read cancelled this way leaves the line as it was and starts no other read.
    /// </summary>
    [Theory]
    [MemberData(nameof(TeamKinds))]
    public void DisposingTheTabCancelsAnInFlightHostsRead(string kind)
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        ResolveAs(squad, kind);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var read = new TaskCompletionSource<SquadClients>(TaskCreationOptions.RunContinuationsAsynchronously);
        squad.Hosts.With = (_, ct) =>
        {
            ct.Register(() => read.TrySetCanceled(ct));
            started.TrySetResult();
            return read.Task;
        };
        var vm = SquadTabs.For(ui, squad);
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);
        vm.IsOpen = true;
        ui.RunUntil(started.Task);

        var token = Assert.Single(squad.Hosts.Tokens);
        Assert.True(token.CanBeCanceled, "The hosts read was not given the load's token, so closing the tab cannot stop it.");
        Assert.False(token.IsCancellationRequested);

        squad.Hosts.Close();
        vm.Dispose();

        Assert.True(token.IsCancellationRequested, "Disposing the tab did not cancel the hosts read.");
        Assert.True(read.Task.IsCanceled);
        SquadTabs.Settle(ui, vm.Loading);
        Assert.True(vm.Loading.IsCompletedSuccessfully);
        Assert.Empty(squad.Hosts.CallsAfterClose);
        Assert.Single(squad.Hosts.Projects);
        Assert.Equal(SquadTabViewModel.NotOpenedText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>
    /// Risk 13 and #247 E7: disposing a tab that has loaded its hosts starts no further hosts read, for
    /// every kind of team, and neither does opening it again. The reader fails any call after it is
    /// closed, so a read started from Dispose is caught however it was set up during the load.
    /// </summary>
    [Theory]
    [MemberData(nameof(TeamKinds))]
    public void DisposingALoadedTabReadsNoHosts(string kind)
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        ResolveAs(squad, kind);
        squad.Hosts.Answer = new(ConfigStatus.Read, ["claude"]);
        var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);
        Assert.True(vm.Loading.IsCompletedSuccessfully);
        Assert.Single(squad.Hosts.Projects);
        Assert.Equal("claude", vm.HostsText);

        squad.Hosts.Close();
        vm.Dispose();
        Assert.Empty(squad.Hosts.CallsAfterClose);

        vm.IsOpen = false;
        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);
        ui.Drain();

        Assert.Empty(squad.Hosts.CallsAfterClose);
        Assert.Single(squad.Hosts.Projects);
        Assert.Equal("claude", vm.HostsText);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    }

    // ---- The view: hosts, warning and command; untrusted names shown literally (SEC-10) ----

    [Fact]
    public Task TheViewShowsTheHostsTheWarningAndTheCommand() => headless.RunAsync(() =>
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(ConfigStatus.Read, ["claude", "cursor"]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);
        var window = Show(vm);
        try
        {
            Assert.Equal("claude, cursor", Named<SelectableTextBlock>(window, "HostsText").Text);
            Assert.True(Named<Border>(window, "HostsWarning").IsEffectivelyVisible);
            Assert.Equal(SquadHosts.WarningText, Named<TextBlock>(window, "HostsWarningText").Text);
            var command = Named<SelectableTextBlock>(window, "AddCopilotCommand");
            Assert.Equal("squad client add copilot", command.Text);
            Assert.Equal(
                "Command to add Copilot: squad client add copilot",
                Avalonia.Automation.AutomationProperties.GetName(command));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TheViewHidesTheWarningWhenCopilotIsConfigured() => headless.RunAsync(() =>
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(ConfigStatus.Read, ["copilot", "claude"]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);
        var window = Show(vm);
        try
        {
            Assert.Equal("copilot, claude", Named<SelectableTextBlock>(window, "HostsText").Text);
            Assert.False(Named<Border>(window, "HostsWarning").IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// SEC-10. Core drops a host name that is not a valid name (SEC-11), but the tab does not rely on
    /// that: a name with markup, control and bidirectional characters that got past Core is shown
    /// escaped, and the warning, which is fixed app text, never repeats it.
    /// </summary>
    [Fact]
    public Task AHostileHostNameIsShownLiterallyAndNeverInTheWarning() => headless.RunAsync(() =>
    {
        const string Hostile = "<b>x</b>\u001b[31m\u202Eevil\nnext";
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        squad.Hosts.Answer = new(ConfigStatus.Read, [Hostile]);
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);
        var window = Show(vm);
        try
        {
            var shown = Named<SelectableTextBlock>(window, "HostsText").Text!;
            Assert.Equal(Core.Approvals.ApprovalText.MakeVisible(Hostile), shown);
            Assert.StartsWith("<b>x</b>", shown, StringComparison.Ordinal);
            Assert.DoesNotContain('\u001b', shown);
            Assert.DoesNotContain('\u202E', shown);
            Assert.DoesNotContain('\n', shown);
            Assert.Empty(Named<SelectableTextBlock>(window, "HostsText").Inlines ?? []);

            var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Text is not null).Select(block => block.Text!).ToList();
            Assert.All(texts, text => Assert.DoesNotContain('\u001b', text));
            Assert.All(texts, text => Assert.DoesNotContain('\u202E', text));
            Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
            Assert.DoesNotContain("evil", SquadHosts.WarningText, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Makes <paramref name="squad"/>'s resolver answer for a local team, a followed linked team or one not followed.</summary>
    private void ResolveAs(FakeSquad squad, string kind) =>
        squad.Resolution = kind switch
        {
            "local" => null,
            "linked-followed" => _ => new SquadRootResolution.Linked(FakeSquad.FollowedRoot(_tree.Outside), "Followed."),
            _ => _ => new SquadRootResolution.Linked(null, "Not followed."),
        };

    /// <summary>A tab over <see cref="_tree"/> with Core's real config and hosts readers, opened and loaded.</summary>
    private SquadTabViewModel Opened()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { MarkerDirectory = _tree.Project };
        var vm = RealReaders(ui, squad);
        Open(ui, vm);
        return vm;
    }

    /// <summary>A tab with Core's real config and hosts readers; detection, the resolver, the roster, documents and health are <paramref name="squad"/>'s.</summary>
    private static SquadTabViewModel RealReaders(ManualUiDispatcher ui, FakeSquad squad)
    {
        var config = new SquadConfigReader();
        return new SquadTabViewModel(squad, squad, config, new SquadClientsReader(config), squad, squad, squad, ui);
    }

    private static void Open(ManualUiDispatcher ui, SquadTabViewModel vm)
    {
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);
        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);
    }

    private static Window Show(SquadTabViewModel vm)
    {
        var view = new SquadTabView { DataContext = vm };
        var window = new Window { Width = 900, Height = 700, Content = view };
        window.Show();
        Named<TabItem>(window, "ModelsSection").IsSelected = true;
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");
}

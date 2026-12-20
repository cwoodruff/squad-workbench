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
/// WB-057 (FR-18): the Squad tab shows the hosts from <c>clients</c> in config.json and warns, with the
/// Squad command that adds Copilot, when <c>clients</c> exists and leaves Copilot out. An absent
/// <c>clients</c> key gives no warning. Host names are untrusted text (SEC-10).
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
        var squad = new FakeSquad { ReadThrows = new IOException("boom") };
        using var vm = SquadTabs.For(ui, squad);
        Open(ui, vm);

        Assert.Equal(SquadTabViewModel.HostsUnknownText, vm.HostsText);
        Assert.Null(vm.HostsWarning);
    }

    /// <summary>Risk 13: the hosts are part of the config read, which waits for the tab to be opened.</summary>
    [Fact]
    public void NothingAboutHostsIsReadUntilTheTabIsOpened()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Config = Configs.Empty(ConfigStatus.Read) with { Clients = ["claude"] } };
        using var vm = SquadTabs.For(ui, squad);
        vm.Update(FakeSessionManager.Info(SessionId.New(), workingDirectory: "/work/project"));
        SquadTabs.Settle(ui, vm.Detection);

        Assert.Equal(["detect"], squad.Calls);
        Assert.Equal(SquadTabViewModel.NotOpenedText, vm.HostsText);
        Assert.Null(vm.HostsWarning);

        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);
        Assert.Contains("config", squad.Calls);
        Assert.Equal(SquadHosts.WarningText, vm.HostsWarning);
    }

    // ---- The view: hosts, warning and command; untrusted names shown literally (SEC-10) ----

    [Fact]
    public Task TheViewShowsTheHostsTheWarningAndTheCommand() => headless.RunAsync(() =>
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Config = Configs.Empty(ConfigStatus.Read) with { Clients = ["claude", "cursor"] } };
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
        var squad = new FakeSquad { Config = Configs.Empty(ConfigStatus.Read) with { Clients = ["copilot", "claude"] } };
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
        var squad = new FakeSquad { Config = Configs.Empty(ConfigStatus.Read) with { Clients = [Hostile] } };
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

    /// <summary>A tab over <see cref="_tree"/> with the real config reader, opened and loaded.</summary>
    private SquadTabViewModel Opened()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { MarkerDirectory = _tree.Project };
        var vm = new SquadTabViewModel(squad, new SquadConfigReader(), squad, squad, squad, ui);
        Open(ui, vm);
        return vm;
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

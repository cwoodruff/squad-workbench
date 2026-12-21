using System.Reflection;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Workbench.App.Approvals;
using Workbench.App.Converters;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.ViewModels;
using Workbench.App.ViewModels.Squad;
using Workbench.App.Views;
using Workbench.Core.Approvals;
using Workbench.Core.Health;
using Workbench.Core.Sessions;
using Workbench.Core.SquadContext;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-056 acceptance: the Squad tab is hidden for a folder that is not a Squad project, each health
/// status has a distinct and accessible presentation, and document text containing markup is shown
/// literally (SEC-10). Also the issue's tasks: the roster with roles and source, the document tabs and
/// member documents, the model summary, health with the reason when unavailable, and nothing read
/// until the tab is opened.
/// </summary>
[Trait("Category", "WB-056")]
public sealed class SquadTabTests(HeadlessSetup headless)
{
    private const string Markup = "<b>bold</b> **strong** [link](https://example.com) <TextBlock Text=\"x\"/> &amp; <Run>run</Run> # Heading";

    private static SessionInfo Info(string workingDirectory = "/work/project") =>
        FakeSessionManager.Info(SessionId.New(), workingDirectory: workingDirectory);

    private static SquadMember Member(string name, string? role = null, string? id = "member", string? authority = null, params string[] hints) =>
        new(name, role, authority, hints, id);

    /// <summary>A view model that has detected its project (and, with <paramref name="open"/>, been opened and loaded).</summary>
    private static SquadTabViewModel Ready(ManualUiDispatcher ui, FakeSquad squad, bool open = true)
    {
        var vm = SquadTabs.For(ui, squad);
        vm.Update(Info());
        SquadTabs.Settle(ui, vm.Detection);
        if (open)
        {
            vm.IsOpen = true;
            SquadTabs.Settle(ui, vm.Loading);
        }

        return vm;
    }

    /// <summary>
    /// Asserts that the load has ended and has released the document reads, and returns what they
    /// were given. Every branch of the load settles the root before the load completes, so this is
    /// checked at once once <see cref="SquadTabViewModel.Loading"/> has completed, with no wait: a
    /// branch that forgot to settle it fails here with an assertion instead of leaving a document
    /// tab waiting until the hang guard.
    /// </summary>
    private static SquadRootResolution? LoadEndedAndDocumentsReleased(SquadTabViewModel vm)
    {
        Assert.True(vm.Loading.IsCompletedSuccessfully, "The load did not end in a terminal state.");
        Assert.True(
            vm.RootForDocuments.IsCompletedSuccessfully,
            "The load ended without settling the root, so every document tab would wait for a root that never comes.");
        return vm.RootForDocuments.Result;
    }

    // ---- AC 1: hidden for a folder that is not a Squad project ----

    [Fact]
    public Task TheTabIsHiddenForAFolderThatIsNotASquadProject() => headless.RunAsync(() =>
    {
        foreach (var (kind, visible) in new[] { (ProjectKind.Plain, false), (ProjectKind.Squad, true) })
        {
            var ui = new ManualUiDispatcher();
            var squad = new FakeSquad { Kind = kind };
            using var rig = new DetailRig(ui, squad);
            var detail = rig.Detail;
            SquadTabs.Settle(ui, detail.Squad.Detection);
            var window = new Window { Width = 900, Height = 700, Content = new SessionDetailView { DataContext = detail } };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                Assert.Equal(visible, Named<TabItem>(window, "SquadTab").IsVisible);
                Assert.Equal(visible, detail.Squad.IsSquadProject);

                // Only detection ran: the tab has not been opened.
                Assert.Equal(["detect"], squad.Calls);
            }
            finally
            {
                window.Close();
            }
        }
    });

    /// <summary>
    /// Risk 13 (decision 1f as amended for #55): a document read or a root resolution can start
    /// squad health, so neither may run on the session-start path. A session that starts, runs and
    /// ends with its detail screen open reads nothing but detection until the user opens the tab.
    /// The screen is built through the real detail-screen and Squad tab factories (<see cref="DetailRig"/>),
    /// so a read in either factory's body fails here too (Kane #247 F1 and F2).
    /// </summary>
    [Fact]
    public void SessionStartAndTheDetailScreenReadNothingButDetection()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        using var rig = new DetailRig(ui, squad);
        SquadTabs.Settle(ui, rig.Detail.Squad.Detection);
        foreach (var status in new[] { SessionStatus.Starting, SessionStatus.Running, SessionStatus.Completed })
        {
            var info = FakeSessionManager.Info(rig.Id, workingDirectory: "/work/hosted") with { Status = status };
            rig.Manager.Raise(SessionNotificationKind.Changed, info);
            for (var i = 0; i < 20; i++)
            {
                rig.Time.Advance(SessionFeed.DefaultInterval);
                ui.Drain();
            }
        }

        Assert.True(rig.Detail.Squad.IsSquadProject);
        Assert.Equal(["detect"], squad.Calls);
        Assert.False(rig.Detail.Squad.Team.IsRequested);

        rig.Detail.Squad.IsOpen = true;
        SquadTabs.Settle(ui, rig.Detail.Squad.Loading);
        Assert.Contains(squad.Calls, call => call.StartsWith("health:", StringComparison.Ordinal));
    }

    [Fact]
    public void AFolderThatCannotBeCheckedGetsNoSquadTab()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { DetectThrows = new InvalidOperationException("unexpected") };
        using var vm = SquadTabs.For(ui, squad);

        vm.Update(Info());
        SquadTabs.Settle(ui, vm.Detection);
        vm.IsOpen = true;
        ui.Drain();

        // The failure ends in a terminal state on the UI thread, not an exception left on the task.
        Assert.True(vm.Detection.IsCompletedSuccessfully);
        Assert.False(vm.IsSquadProject);
        Assert.Equal(["detect"], squad.Calls);
    }

    [Fact]
    public void DetectionRunsOnceForTheFirstUpdate()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        using var vm = SquadTabs.For(ui, squad);

        vm.Update(Info());
        vm.Update(Info());
        SquadTabs.Settle(ui, vm.Detection);
        vm.Update(Info());

        Assert.Equal(["detect"], squad.Calls);
    }

    // ---- Task: load nothing until it is opened ----

    [Fact]
    public void NothingIsReadUntilTheTabIsOpenedAndEachDocumentWhenItsTabIsOpened()
    {
        var ui = new ManualUiDispatcher();
        var marker = Directory.CreateTempSubdirectory("wb-056-").FullName;
        try
        {
            var squad = new FakeSquad { MarkerDirectory = marker, Roster = new(RosterSource.TeamMd, [Member("Lambert", "UI Engineer", "lambert")], []) };
            using var vm = Ready(ui, squad, open: false);

            // Selecting a document tab before the Squad tab has been opened reads nothing.
            vm.Team.IsSelected = true;
            ui.Drain();
            Assert.Equal(["detect"], squad.Calls);
            Assert.Equal(SquadTabViewModel.NotOpenedText, vm.StatusText);
            Assert.False(vm.Team.IsRequested);

            // No member, so no Charter or History button, exists before the tab is opened: that is
            // why OpenMemberDocument needs no "not opened yet" check of its own (Bishop #247 R1).
            Assert.Empty(vm.Members);

            vm.IsOpen = true;
            SquadTabs.Settle(ui, vm.Loading);
            SquadTabs.Settle(ui, vm.Team.Load);

            // Opening resolves the root first (#250), then reads the roster, the config and health (in
            // the project directory), and the document tab already selected.
            var real = RealPath.Resolve(marker);
            Assert.Equal(["detect", "resolve"], squad.Calls.Take(2));
            Assert.Equal(
                new[] { "config", "detect", "document:Team:", "health:" + real, "resolve", "roster" },
                squad.Calls.Order(StringComparer.Ordinal));
            Assert.All(squad.Roots, root => Assert.Equal(real, root.AcceptedRoot));
            Assert.False(vm.Decisions.IsRequested);
            Assert.False(vm.Routing.IsRequested);
            Assert.False(vm.Config.IsRequested);

            vm.Decisions.IsSelected = true;
            SquadTabs.Settle(ui, vm.Decisions.Load);
            vm.Team.IsSelected = false;
            vm.Team.IsSelected = true;
            vm.IsOpen = false;
            vm.IsOpen = true;
            ui.Drain();

            // Each document is read once; reopening reads nothing again.
            Assert.Single(squad.Calls, call => call == "document:Team:");
            Assert.Single(squad.Calls, call => call == "document:Decisions:");
            Assert.Single(squad.Calls, call => call == "resolve");
            Assert.Single(squad.Calls, call => call == "roster");
            Assert.Single(squad.Calls, call => call.StartsWith("health:", StringComparison.Ordinal));
            Assert.Single(vm.Members);
        }
        finally
        {
            Directory.Delete(marker, recursive: true);
        }
    }

    [Fact]
    public Task TheTabsDocumentsAreReadWhenTheirTabsAreSelectedInTheView() => headless.RunAsync(() =>
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        using var vm = Ready(ui, squad, open: false);
        var window = Show(vm);
        try
        {
            var sections = Named<TabControl>(window, "SquadSections");
            sections.SelectedItem = Named<TabItem>(window, "RoutingSection");
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("document:Routing:", squad.Calls);

            vm.IsOpen = true;
            SquadTabs.Settle(ui, vm.Loading);
            SquadTabs.Settle(ui, vm.Routing.Load);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("document:Routing:", squad.Calls);
            Assert.DoesNotContain("document:Team:", squad.Calls);

            sections.SelectedItem = Named<TabItem>(window, "ModelsSection");
            Dispatcher.UIThread.RunJobs();
            SquadTabs.Settle(ui, vm.Config.Load);
            Assert.Contains("document:Config:", squad.Calls);
        }
        finally
        {
            window.Close();
        }
    });

    // ---- Task: roster with roles and the roster source ----

    [Fact]
    public void TheRosterShowsRolesAndItsSource()
    {
        foreach (var source in new[] { RosterSource.CapabilitiesBlock, RosterSource.TeamMd, RosterSource.None })
        {
            var ui = new ManualUiDispatcher();
            var squad = new FakeSquad
            {
                Roster = new(
                    source,
                    source == RosterSource.None ? [] : [Member("Ripley", "Lead / Architect", "ripley", "review, edit", "architecture", "triage"), Member("Fact Checker", null, "fact-checker")],
                    [new SquadWarning(SquadWarningKind.InvalidName, "A member's folder name is not a valid name.")]),
            };
            using var vm = Ready(ui, squad);

            Assert.Equal(SquadTabViewModel.SourceText(source), vm.RosterSource);
            Assert.Equal(["A member's folder name is not a valid name."], vm.RosterWarnings);
            if (source == RosterSource.None)
            {
                Assert.Empty(vm.Members);
                continue;
            }

            Assert.Equal(["Ripley", "Fact Checker"], vm.Members.Select(member => member.Name.Text));
            Assert.Equal("Lead / Architect", vm.Members[0].Role!.Text);
            Assert.Equal("review, edit", vm.Members[0].Authority!.Text);
            Assert.Equal("architecture, triage", vm.Members[0].RoutingHints!.Text);
            Assert.Null(vm.Members[1].Role);
            Assert.Equal("Ripley, Lead / Architect", vm.Members[0].AccessibleName);
        }

        Assert.Contains("Team Capabilities block", SquadTabViewModel.SourceText(RosterSource.CapabilitiesBlock), StringComparison.Ordinal);
        Assert.Contains("team.md", SquadTabViewModel.SourceText(RosterSource.TeamMd), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public Task RosterTextIsEscapedAndCappedWithTheCutMarkerApart() => headless.RunAsync(() =>
    {
        var longName = "Evil\u202Egnp.exe\nInjected: done " + new string('x', 400);
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Roster = new(RosterSource.TeamMd, [Member(longName, "Role\u0007<b>x</b>", "evil")], []) };
        using var vm = Ready(ui, squad);

        var member = Assert.Single(vm.Members);
        var expected = ApprovalText.Shorten(longName, SquadText.NameLimit);
        Assert.Equal(expected.Shown, member.Name.Text);
        Assert.Equal(ApprovalText.CutMarker(expected.Hidden), member.Name.CutMarker);
        Assert.Contains("\\u{202E}", member.Name.Text, StringComparison.Ordinal);
        Assert.Contains("\\n", member.Name.Text, StringComparison.Ordinal);
        Assert.Equal("Role\\u{0007}<b>x</b>", member.Role!.Text);
        Assert.Null(member.Role.CutMarker);

        var window = Show(vm);
        try
        {
            var texts = VisibleTexts(window);
            Assert.DoesNotContain(texts, text => text.Contains('\u202E', StringComparison.Ordinal) || text.Contains('\n', StringComparison.Ordinal) || text.Contains('\u0007', StringComparison.Ordinal));

            // The cut marker is its own, differently styled TextBlock, outside the escaped name.
            var marker = window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == member.Name.CutMarker);
            Assert.Equal(Avalonia.Media.FontStyle.Italic, marker.FontStyle);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), block => block.Text == member.Name.Text);

            // The row's screen-reader name is the escaped name and role, never the view model's ToString.
            var item = window.GetVisualDescendants().OfType<ListBoxItem>().Single(row => row.DataContext == member);
            var spoken = ControlAutomationPeer.CreatePeerForElement(item).GetName();
            Assert.Equal(member.AccessibleName, spoken);
            Assert.DoesNotContain('\u202E', spoken);
        }
        finally
        {
            window.Close();
        }
    });

    // ---- Task: open a member to read charter or history ----

    [Fact]
    public void OpeningAMemberReadsItsCharterOrHistoryByRosterId()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Roster = new(RosterSource.TeamMd, [Member("Lambert", "UI Engineer", "lambert")], []) };
        using var vm = Ready(ui, squad);
        var member = Assert.Single(vm.Members);

        member.OpenCharterCommand.Execute(null);
        SquadTabs.Settle(ui, vm.MemberDocument!.Load);
        Assert.Equal("Charter of Lambert", vm.MemberDocument.Title);
        Assert.Equal(["Charter lambert"], vm.MemberDocument.Lines.Select(line => line.Text));

        member.OpenHistoryCommand.Execute(null);
        SquadTabs.Settle(ui, vm.MemberDocument!.Load);
        Assert.Equal("History of Lambert", vm.MemberDocument.Title);
        Assert.Equal(["History lambert"], vm.MemberDocument.Lines.Select(line => line.Text));

        Assert.Contains("document:Charter:lambert", squad.Calls);
        Assert.Contains("document:History:lambert", squad.Calls);
    }

    [Fact]
    public void AMemberWithoutAValidIdOffersNoDocuments()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Roster = new(RosterSource.TeamMd, [Member("../../.ssh", null, id: null)], []) };
        using var vm = Ready(ui, squad);
        var member = Assert.Single(vm.Members);

        Assert.False(member.HasDocuments);
        Assert.False(member.OpenCharterCommand.CanExecute(null));
        Assert.False(member.OpenHistoryCommand.CanExecute(null));
        Assert.Equal(SquadMemberViewModel.NoDocumentsText, member.NoDocumentsReason);
        Assert.Null(vm.MemberDocument);
        Assert.DoesNotContain(squad.Calls, call => call.StartsWith("document:", StringComparison.Ordinal));
    }

    // ---- Task: model summary ----

    [Fact]
    public void TheModelSummaryShowsTheDefaultModelProfileCostCeilingEconomyModeAndOverrides()
    {
        var ui = new ManualUiDispatcher();
        var config = Configs.Empty(ConfigStatus.Read) with
        {
            DefaultModel = "claude-sonnet-4.5",
            ModelProfile = ModelProfile.QualityFirst,
            MaxCategory = CostCategory.Versatile,
            EconomyMode = true,
            AgentModelOverrides = new Dictionary<string, string> { ["parker"] = "gpt-5", ["bishop"] = "claude-opus-4.1" },
            Warnings = [new SquadWarning(SquadWarningKind.InvalidName, "A host name in clients is not a valid name, so it was ignored.")],
        };
        var squad = new FakeSquad { Config = config };
        using var vm = Ready(ui, squad);

        Assert.Equal(
            [
                new SquadSummaryRow("Default model", "claude-sonnet-4.5"),
                new SquadSummaryRow("Model profile", "quality-first"),
                new SquadSummaryRow("Cost ceiling", "versatile"),
                new SquadSummaryRow("Economy mode (legacy)", "On"),
            ],
            vm.ModelSummary);
        Assert.Equal([new SquadSummaryRow("bishop", "claude-opus-4.1"), new SquadSummaryRow("parker", "gpt-5")], vm.ModelOverrides);
        Assert.Equal(["A host name in clients is not a valid name, so it was ignored."], vm.ConfigNotices);
    }

    [Fact]
    public void AnAbsentConfigSaysSoAndLeavesEveryValueNotSet()
    {
        var ui = new ManualUiDispatcher();
        using var vm = Ready(ui, new FakeSquad { Config = Configs.Empty(ConfigStatus.Absent) });

        Assert.All(vm.ModelSummary, row => Assert.Equal(SquadTabViewModel.NotSet, row.Value));
        Assert.Empty(vm.ModelOverrides);
        Assert.Equal(["There is no config.json, so Squad's defaults apply."], vm.ConfigNotices);
    }

    // ---- Task: health per check with all five statuses and the reason when unavailable; AC 2 ----

    private static readonly HealthStatus[] AllStatuses = Enum.GetValues<HealthStatus>();

    [Fact]
    public Task EachHealthStatusHasADistinctAccessiblePresentation() => headless.RunAsync(() =>
    {
        // The five Squad 2.0 statuses plus Unknown, one check each.
        Assert.Equal(6, AllStatuses.Length);
        var checks = AllStatuses.Select((status, index) => new HealthCheck(HealthCheck.KnownIds[index % 5], status, $"message {index}", [])).ToList();
        var ui = new ManualUiDispatcher();
        using var vm = Ready(ui, new FakeSquad { Health = new(true, null, "2.0.0", false, checks, null) });

        var looks = AllStatuses.Select(SquadHealthViewModel.Look).ToList();
        Assert.Equal(looks.Count, looks.Select(look => look.Glyph).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(looks.Count, looks.Select(look => look.Label).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(looks.Count, looks.Select(look => look.Tone).Distinct().Count());
        Assert.Equal(looks.Count, looks.Select(look => SquadConverters.Brush(look.Tone).ToString()).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["Pass", "Information", "Warning", "Fail", "Skipped", "Unknown"], looks.Select(look => look.Label));

        var window = Show(vm);
        try
        {
            Named<TabControl>(window, "SquadSections").SelectedItem = Named<TabItem>(window, "HealthSection");
            Dispatcher.UIThread.RunJobs();

            var rows = window.GetVisualDescendants().OfType<ListBoxItem>().Where(item => item.DataContext is SquadHealthCheckRow).ToList();
            Assert.Equal(6, rows.Count);
            for (var i = 0; i < rows.Count; i++)
            {
                var row = (SquadHealthCheckRow)rows[i].DataContext!;
                var look = looks[i];
                Assert.Equal(look, row.Look);

                // Not colour alone: the glyph and the words are on screen, and the status is spoken in words.
                var blocks = rows[i].GetVisualDescendants().OfType<TextBlock>().ToList();
                Assert.Contains(blocks, block => block.Name == "StatusGlyph" && block.Text == look.Glyph);
                Assert.Contains(blocks, block => block.Name == "StatusLabel" && block.Text == look.Label);
                var spoken = ControlAutomationPeer.CreatePeerForElement(rows[i]).GetName();
                Assert.Equal($"{row.Name}: {look.Label}. message {i}", spoken);
            }

            Assert.Equal(6, rows.Select(row => ControlAutomationPeer.CreatePeerForElement(row).GetName()).Distinct(StringComparer.Ordinal).Count());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void AnUnknownCheckIdIsShownAsUnknownAndKnownIdsAsThemselves()
    {
        var checks = new List<HealthCheck>
        {
            new("team", HealthStatus.Pass, null, []),
            new("future-check", HealthStatus.Warn, "w", []),
            new(HealthCheck.UnknownId, HealthStatus.Unknown, null, []),
        };
        var ui = new ManualUiDispatcher();
        using var vm = Ready(ui, new FakeSquad { Health = new(true, null, null, true, checks, null) });

        Assert.Equal(["team", "unknown", "unknown"], vm.Health.Checks.Select(row => row.Name));
        Assert.Equal("Overall: pass.", vm.Health.Summary);
        Assert.Equal("team: Pass", vm.Health.Checks[0].AccessibleName);
    }

    [Fact]
    public void UnavailableHealthShowsTheReason()
    {
        var ui = new ManualUiDispatcher();
        using var vm = Ready(ui, new FakeSquad { Health = new(false, "The squad command was not found on PATH.", null, null, [], null) });

        Assert.Equal(SquadHealthViewModel.UnavailablePrefix + "The squad command was not found on PATH.", vm.Health.Summary);
        Assert.Empty(vm.Health.Checks);
    }

    [Fact]
    public void HealthWithAVersionAndAFailingReportSaysSo()
    {
        var ui = new ManualUiDispatcher();
        var checks = new List<HealthCheck> { new("routing", HealthStatus.Fail, "routing.md is missing", ["see docs"]) };
        using var vm = Ready(ui, new FakeSquad { Health = new(true, null, "2.0.1", false, checks, null) });

        Assert.Equal("Overall: fail. Squad 2.0.1.", vm.Health.Summary);
        var row = Assert.Single(vm.Health.Checks);
        Assert.True(row.HasDiagnostics);
        Assert.Equal("routing: Fail. routing.md is missing", row.AccessibleName);
    }

    // ---- AC 3: document text containing markup is shown literally (SEC-10) ----

    [Fact]
    [Trait("Security", "SEC-10")]
    public Task DocumentTextContainingMarkupIsShownLiterally() => headless.RunAsync(() =>
    {
        // The real Core readers over a real Squad project, so the whole path from file to screen is covered.
        var project = RealPath.Resolve(Directory.CreateTempSubdirectory("wb-056-markup-").FullName);
        try
        {
            var squadDir = Directory.CreateDirectory(Path.Combine(project, ".squad")).FullName;
            var team = "# Team\r\n\r\n" + Markup + "\n| Name | Role |\n|---|---|\n| <i>Kane</i> | Tests\u202E |\nlast line\\";
            File.WriteAllText(Path.Combine(squadDir, "team.md"), team);

            using var host = new TestAppHost();
            var ui = new ManualUiDispatcher();
            var squad = new FakeSquad { MarkerDirectory = project };
            using var vm = new SquadTabViewModel(
                squad,
                squad,
                host.Get<ISquadConfigReader>(),
                host.Get<ISquadClientsReader>(),
                host.Get<ISquadRosterReader>(),
                host.Get<ISquadDocumentProvider>(),
                squad,
                ui);
            vm.Update(Info(project));
            SquadTabs.Settle(ui, vm.Detection);
            vm.IsOpen = true;
            vm.Team.IsSelected = true;
            SquadTabs.Settle(ui, vm.Loading);
            SquadTabs.Settle(ui, vm.Team.Load);

            Assert.Equal(
                ["# Team", string.Empty, Markup, "| Name | Role |", "|---|---|", "| <i>Kane</i> | Tests\\u{202E} |", "last line\\"],
                vm.Team.Lines.Select(line => line.Text));
            Assert.Null(vm.Team.Notice);

            var window = Show(vm);
            try
            {
                Named<TabControl>(window, "SquadSections").SelectedItem = Named<TabItem>(window, "TeamSection");
                Dispatcher.UIThread.RunJobs();

                var document = Named<SquadDocumentView>(window, "TeamDocument");
                var blocks = document.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && !string.IsNullOrEmpty(block.Text)).ToList();

                // The markup is on screen character for character, as plain text: no inline was built from it.
                Assert.Contains(blocks, block => block.Text == Markup);
                Assert.Contains(blocks, block => block.Text == "| <i>Kane</i> | Tests\\u{202E} |");
                Assert.All(blocks, block => Assert.True(block.Inlines is null || block.Inlines.Count == 0 || block.Inlines.All(inline => inline is Run run && run.Text == block.Text)));
                Assert.DoesNotContain(blocks, block => block.Text!.Contains('\u202E', StringComparison.Ordinal) || block.Text.Contains('\r', StringComparison.Ordinal));
                Assert.DoesNotContain(blocks, block => block.FontWeight == Avalonia.Media.FontWeight.Bold);

                var line = document.GetVisualDescendants().OfType<ListBoxItem>().Single(item => item.DataContext is SquadDocumentLine { Text: Markup });
                Assert.Equal(Markup, ControlAutomationPeer.CreatePeerForElement(line).GetName());
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    });

    [Fact]
    [Trait("Security", "SEC-10")]
    public void DocumentLinesKeepLineBreaksAndEscapeEverythingElse()
    {
        Assert.Equal([string.Empty], SquadText.Lines(string.Empty).Select(line => line.Text));
        Assert.Equal(["a", "b"], SquadText.Lines("a\r\nb\n").Select(line => line.Text));
        Assert.Equal(["a\\rb", string.Empty, "c"], SquadText.Lines("a\rb\n\nc").Select(line => line.Text));
        Assert.Equal(["tab\\there", "nul\\u{0000}", "bidi\\u{2067}x", "space\\u{00A0}x"], SquadText.Lines("tab\there\nnul\0\nbidi\u2067x\nspace\u00A0x").Select(line => line.Text));

        // A trailing backslash is a literal backslash: the line break that follows is not shown as an escape.
        Assert.Equal(["end\\", "next"], SquadText.Lines("end\\\nnext").Select(line => line.Text));
        Assert.Equal(["\\\\n literal"], SquadText.Lines("\\n literal").Select(line => line.Text));

        // A long line is cut into chunks on code-point boundaries before escaping; together they are the escaped line.
        var emoji = "\U0001F600";
        var longLine = new string('a', SquadText.ChunkLength - 1) + emoji + new string('\u0001', 10);
        var chunks = SquadText.Lines(longLine).Select(line => line.Text).ToList();
        Assert.Equal(2, chunks.Count);
        Assert.Equal(new string('a', SquadText.ChunkLength - 1), chunks[0]);
        Assert.Equal(ApprovalText.MakeVisible(longLine), string.Concat(chunks));
    }

    [Fact]
    public Task ADocumentAtTheCapIsVirtualizedInTheView() => headless.RunAsync(() =>
    {
        // The worst case for escaping: a document at the provider's cap made only of control characters, on one line.
        // The evidence is that the list virtualizes (only some rows are realized), not how long it took.
        var content = new string('\u0001', ISquadDocumentProvider.MaxBytes);
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { Documents = _ => new SquadDocumentResult.Found(content, Truncated: true) };
        using var vm = Ready(ui, squad);
        vm.Team.IsSelected = true;
        SquadTabs.Settle(ui, vm.Team.Load);
        Assert.Equal((ISquadDocumentProvider.MaxBytes + SquadText.ChunkLength - 1) / SquadText.ChunkLength, vm.Team.Lines.Count);

        var window = Show(vm);
        try
        {
            Named<TabControl>(window, "SquadSections").SelectedItem = Named<TabItem>(window, "TeamSection");
            Dispatcher.UIThread.RunJobs();
            var realized = Named<SquadDocumentView>(window, "TeamDocument").GetVisualDescendants().OfType<ListBoxItem>().Count();
            Assert.InRange(realized, 1, vm.Team.Lines.Count - 1);
            Assert.Equal("Only the first 256 KB of this document is shown.", vm.Team.Notice);
        }
        finally
        {
            window.Close();
        }
    });

    // ---- Every document outcome, including #54 and #55's ----

    [Fact]
    public void EveryDocumentOutcomeHasItsOwnNotice()
    {
        var outcomes = new SquadDocumentResult[]
        {
            new SquadDocumentResult.Found("text", Truncated: false),
            new SquadDocumentResult.Found(string.Empty, Truncated: false),
            new SquadDocumentResult.Found("start", Truncated: true),
            SquadDocumentResult.Absent.Instance,
            new SquadDocumentResult.Refused(SquadDocumentRefusal.OutsideRoot, "The document is outside the squad directory, so it was not read."),
            new SquadDocumentResult.StoredOnBackend("orphan", "Decisions live on the squad-state branch."),
            new SquadDocumentResult.LinkedTeam("This team is linked from another folder. Turn on \"Follow external Squad state\" in Settings to read it."),
        };
        var ui = new ManualUiDispatcher();
        var notices = new List<string?>();
        var lines = new List<int>();
        foreach (var outcome in outcomes)
        {
            var document = new SquadDocumentViewModel("doc", _ => Task.FromResult(outcome), ui, CancellationToken.None);
            document.EnsureLoaded();
            Assert.Equal(SquadDocumentViewModel.ReadingText, document.Notice);
            SquadTabs.Settle(ui, document.Load);
            notices.Add(document.Notice);
            lines.Add(document.Lines.Count);
        }

        Assert.Equal(
            [
                null,
                SquadDocumentViewModel.EmptyText,
                "Only the first 256 KB of this document is shown.",
                SquadDocumentViewModel.AbsentText,
                SquadDocumentViewModel.RefusedPrefix + "The document is outside the squad directory, so it was not read.",
                SquadDocumentViewModel.StoredOnBackendPrefix + "\u201Corphan\u201D, and the copy in the working tree may be stale. Decisions live on the squad-state branch.",
                "This team is linked from another folder. Turn on \"Follow external Squad state\" in Settings to read it.",
            ],
            notices);
        Assert.Equal([1, 0, 1, 0, 0, 0, 0], lines);
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void BackendAndLinkedTeamTextIsEscaped()
    {
        Assert.Equal(
            SquadDocumentViewModel.StoredOnBackendPrefix + "\u201Cx\\u{202E}y\u201D, and the copy in the working tree may be stale. a\\nb",
            SquadDocumentViewModel.NoticeFor(new SquadDocumentResult.StoredOnBackend("x\u202Ey", "a\nb")));
        Assert.Equal("line\\u{0007}", SquadDocumentViewModel.NoticeFor(new SquadDocumentResult.LinkedTeam("line\u0007")));
        Assert.Equal(SquadDocumentViewModel.RefusedPrefix + "r\\u{200B}", SquadDocumentViewModel.NoticeFor(new SquadDocumentResult.Refused(SquadDocumentRefusal.Unreadable, "r\u200B")));
    }

    // ---- Failures end in a plain notice, never a stuck "reading" ----

    [Fact]
    public void ReadersThatThrowEndInPlainNoticesNotAStuckReadingState()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { ReadThrows = new InvalidOperationException("boom") };
        using var vm = Ready(ui, squad);
        vm.Team.IsSelected = true;
        SquadTabs.Settle(ui, vm.Team.Load);

        Assert.Equal(SquadTabViewModel.RosterFailedText, vm.RosterSource);
        Assert.Equal([SquadTabViewModel.ConfigFailedText], vm.ConfigNotices);
        Assert.Equal(SquadHealthViewModel.FailedText, vm.Health.Summary);
        Assert.Equal(SquadDocumentViewModel.FailedText, vm.Team.Notice);
        Assert.DoesNotContain("boom", vm.RosterSource + vm.Health.Summary + vm.Team.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnresolvableSquadDirectoryReadsNothing()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad { MarkerDirectory = "relative/not/qualified" };
        using var vm = Ready(ui, squad);

        // The load ends in a terminal state and releases the documents with no root, so no document
        // waits on a root that never comes.
        Assert.Null(LoadEndedAndDocumentsReleased(vm));
        vm.Team.IsSelected = true;
        SquadTabs.Settle(ui, vm.Team.Load);

        Assert.Equal(SquadTabViewModel.RootUnreadableText, vm.StatusText);
        Assert.Equal(SquadHealthViewModel.FailedText, vm.Health.Summary);
        Assert.Equal(SquadDocumentViewModel.FailedText, vm.Team.Notice);
        Assert.Equal(["detect", "resolve"], squad.Calls);
    }

    // ---- #250: the root comes from ISquadRootResolver, on the load path only ----

    /// <summary>
    /// <c>Linked(followed, _)</c>: the roster, the config, the documents and health are all read
    /// from the followed root, never from the project's own folder, and the resolver's explanation is
    /// shown escaped at the tab level.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    public void AFollowedLinkedTeamIsReadFromTheFollowedRoot()
    {
        var project = Directory.CreateTempSubdirectory("wb-250-project-").FullName;
        var team = Directory.CreateTempSubdirectory("wb-250-team-").FullName;
        try
        {
            var ui = new ManualUiDispatcher();
            var followed = FakeSquad.FollowedRoot(team);
            var squad = new FakeSquad
            {
                MarkerDirectory = project,
                Resolution = _ => new SquadRootResolution.Linked(followed, "Linked\u202E and followed."),
                Roster = new(RosterSource.TeamMd, [Member("Kane", "Tests", "kane")], []),
            };
            using var vm = Ready(ui, squad);
            vm.Team.IsSelected = true;
            SquadTabs.Settle(ui, vm.Team.Load);
            vm.Members.Single().OpenCharterCommand.Execute(null);
            SquadTabs.Settle(ui, vm.MemberDocument!.Load);

            Assert.Equal(["detect", "resolve"], squad.Calls.Take(2));
            Assert.Equal(
                new[] { "config", "detect", "document:Charter:kane", "document:Team:", "health:" + followed.ProjectDirectory, "resolve", "roster" },
                squad.Calls.Order(StringComparer.Ordinal));
            Assert.Equal(4, squad.Roots.Count);
            Assert.All(squad.Roots, root => Assert.Same(followed, root));
            Assert.Equal(ApprovalText.MakeVisible("Linked\u202E and followed."), vm.StatusText);
            Assert.DoesNotContain('\u202E', vm.StatusText!);
            Assert.Equal(["Kane"], vm.Members.Select(member => member.Name.Text));
            Assert.Equal(SquadTabViewModel.SourceText(RosterSource.TeamMd), vm.RosterSource);
            Assert.Null(vm.Team.Notice);
        }
        finally
        {
            Directory.Delete(project, recursive: true);
            Directory.Delete(team, recursive: true);
        }
    }

    /// <summary>
    /// <c>Linked(null, explanation)</c> (WB-055, SEC-08): the tab shows the explanation and reads
    /// nothing else. The project's own roster, config, documents and health are not shown as the
    /// team's, and every document tab says why instead of asking the provider.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    public void ALinkedTeamThatIsNotFollowedShowsTheExplanationAndReadsNothing()
    {
        var ui = new ManualUiDispatcher();
        var answer = new SquadRootResolution.Linked(null, "Not followed.");
        var squad = new FakeSquad { Resolution = _ => answer };
        using var vm = Ready(ui, squad);

        // Checked before a document is opened: the documents must be released with the linked
        // answer, or each document tab would wait for a root that never comes.
        Assert.Same(answer, LoadEndedAndDocumentsReleased(vm));
        foreach (var document in new[] { vm.Team, vm.Decisions, vm.Routing, vm.Config })
        {
            document.IsSelected = true;
            SquadTabs.Settle(ui, document.Load);
            Assert.Equal("Not followed.", document.Notice);
            Assert.Empty(document.Lines);
        }

        Assert.Equal(["detect", "resolve"], squad.Calls);
        Assert.Empty(squad.Roots);
        Assert.Equal("Not followed.", vm.StatusText);
        Assert.Equal(SquadTabViewModel.LinkedNotReadText, vm.RosterSource);
        Assert.Empty(vm.Members);
        Assert.Empty(vm.ModelSummary);
        Assert.Empty(vm.ModelOverrides);
        Assert.Equal([SquadTabViewModel.LinkedNotReadText], vm.ConfigNotices);
        Assert.Equal(SquadTabViewModel.LinkedNotReadText, vm.Health.Summary);
        Assert.Empty(vm.Health.Checks);
    }

    /// <summary>
    /// SEC-10: the resolver's explanation is untrusted text. At the tab level it is escaped and shown
    /// as plain text, character for character, and so is the notice on each document tab.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-10")]
    public Task ALinkedTeamsExplanationIsShownEscapedAsPlainText() => headless.RunAsync(() =>
    {
        const string explanation = "Linked\u202E <b>x</b> [y](https://example.com)\nnext\u0007";
        var escaped = ApprovalText.MakeVisible(explanation);
        var ui = new ManualUiDispatcher();
        var answer = new SquadRootResolution.Linked(null, explanation);
        var squad = new FakeSquad { Resolution = _ => answer };
        using var vm = Ready(ui, squad, open: false);
        var window = Show(vm);
        try
        {
            vm.IsOpen = true;
            SquadTabs.Settle(ui, vm.Loading);
            Assert.Same(answer, LoadEndedAndDocumentsReleased(vm));
            vm.Team.IsSelected = true;
            SquadTabs.Settle(ui, vm.Team.Load);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(escaped, vm.StatusText);
            Assert.Equal(escaped, vm.Team.Notice);
            Assert.DoesNotContain('\u202E', escaped);
            Assert.DoesNotContain('\n', escaped);

            var status = Named<TextBlock>(window, "SquadStatus");
            Assert.True(status.IsEffectivelyVisible);
            Assert.Equal(escaped, status.Text);
            Assert.True(status.Inlines is null || status.Inlines.Count == 0 || status.Inlines.All(inline => inline is Run run && run.Text == status.Text));
            Assert.NotEqual(Avalonia.Media.FontWeight.Bold, status.FontWeight);
            Assert.DoesNotContain(VisibleTexts(window), text => text.Contains('\u202E', StringComparison.Ordinal) || text.Contains('\u0007', StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>
    /// Fail closed: a resolver that throws, answers nothing, or hands out a root whose source does not
    /// match its answer (a local answer with a followed root, a linked answer with a project-local
    /// root) gives the tab nothing to read.
    /// </summary>
    [Theory]
    [InlineData("throws")]
    [InlineData("null")]
    [InlineData("local answer, followed root")]
    [InlineData("linked answer, project-local root")]
    [Trait("Security", "SEC-08")]
    public void AResolverWithoutAReadableRootReadsNothing(string answer)
    {
        var folder = Path.GetTempPath();
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        switch (answer)
        {
            case "throws":
                squad.ResolveThrows = new IOException("boom");
                break;
            case "null":
                squad.Resolution = _ => null;
                break;
            case "local answer, followed root":
                squad.Resolution = _ => new SquadRootResolution.Local(FakeSquad.FollowedRoot(folder));
                break;
            default:
                squad.Resolution = _ => new SquadRootResolution.Linked(FakeSquad.LocalRoot(folder), "Followed.");
                break;
        }

        using var vm = Ready(ui, squad);

        // Checked before a document is opened: a load that faulted, or that ended without releasing
        // the documents, would leave the document waiting.
        Assert.Null(LoadEndedAndDocumentsReleased(vm));
        vm.Team.IsSelected = true;
        SquadTabs.Settle(ui, vm.Team.Load);

        Assert.Equal(["detect", "resolve"], squad.Calls);
        Assert.Equal(SquadTabViewModel.RootUnreadableText, vm.StatusText);
        Assert.Equal(SquadTabViewModel.RosterFailedText, vm.RosterSource);
        Assert.Equal(SquadHealthViewModel.FailedText, vm.Health.Summary);
        Assert.Equal(SquadDocumentViewModel.FailedText, vm.Team.Notice);
        Assert.DoesNotContain("boom", vm.StatusText + vm.RosterSource + vm.Health.Summary + vm.Team.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public void DisposingCancelsAndReadsNothingMore()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        var vm = Ready(ui, squad, open: false);
        vm.Dispose();

        vm.IsOpen = true;
        SquadTabs.Settle(ui, vm.Loading);
        ui.Drain();

        Assert.Equal(["detect"], squad.Calls);
    }

    /// <summary>
    /// #250 specifies <c>ResolveAsync(project, ct)</c>: resolving can start <c>squad health</c>, so
    /// closing the detail screen (which disposes the tab) while the root is being resolved must
    /// cancel the resolve, and nothing is read after it.
    /// </summary>
    [Fact]
    [Trait("Security", "SEC-08")]
    public void DisposingTheTabCancelsAnInFlightResolve()
    {
        var ui = new ManualUiDispatcher();
        var squad = new FakeSquad();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var token = CancellationToken.None;
        var resolve = new TaskCompletionSource<SquadRootResolution>(TaskCreationOptions.RunContinuationsAsynchronously);
        squad.ResolveWith = (_, ct) =>
        {
            ct.Register(() => resolve.TrySetCanceled(ct));
            token = ct;
            started.SetResult();
            return resolve.Task;
        };
        var vm = Ready(ui, squad, open: false);
        vm.IsOpen = true;
        SquadTabs.Settle(ui, started.Task);
        Assert.True(token.CanBeCanceled, "The resolver was not given the load's token, so closing the tab cannot stop it.");
        Assert.False(token.IsCancellationRequested);

        vm.Dispose();

        Assert.True(token.IsCancellationRequested, "Disposing the tab did not cancel the resolve.");
        Assert.True(resolve.Task.IsCanceled);
        SquadTabs.Settle(ui, vm.Loading);
        Assert.True(vm.Loading.IsCompletedSuccessfully);
        Assert.Equal(["detect", "resolve"], squad.Calls);
        Assert.Empty(squad.Roots);
    }

    // ---- Composition ----

    [Fact]
    public void TheAppHostBuildsTheSquadTabFromCoresReaders()
    {
        using var host = new TestAppHost();

        using var tab = host.Get<SquadTabViewModelFactory>().Create();
        Assert.NotNull(tab);

        // #250: the tab resolves its root through Core's registered resolver (WB-055).
        var resolver = host.Get<ISquadRootResolver>();
        Assert.Equal("SquadRootResolver", resolver.GetType().Name);
        Assert.Same(resolver, Field(tab, "_resolver"));

        // Since #245 the registered provider is the linked-team one (WB-055), wrapping the
        // state-backend-aware one (#244, WB-054), which wraps the local provider.
        var documents = host.Get<ISquadDocumentProvider>();
        Assert.Equal("LinkedTeamDocumentProvider", documents.GetType().Name);
        var backendAware = Field(documents, "_inner");
        Assert.Equal("BackendAwareDocumentProvider", backendAware?.GetType().Name);
        var local = Field(backendAware, "_local");
        Assert.Equal("SquadDocumentProvider", local?.GetType().Name);
        Assert.Equal("SquadRootResolver", Field(documents, "_resolver")?.GetType().Name);
        Assert.Equal("SquadHealthRunner", host.Get<ISquadHealthRunner>().GetType().Name);
        Assert.NotNull(host.Host.Services.GetRequiredService<SessionDetailViewModelFactory>());

        static object? Field(object? owner, string name) =>
            owner?.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(owner);
    }

    /// <summary>
    /// A session detail screen with a seeded session, built through <see cref="SessionDetailViewModelFactory"/>
    /// and <see cref="SquadTabViewModelFactory"/>, for the tab-visibility and session-start tests.
    /// </summary>
    private sealed class DetailRig : IDisposable
    {
        private readonly SessionFeed _feed;
        private readonly NeedsYouList _list;
        private readonly NeedsYouFeed _needsYou;

        public DetailRig(ManualUiDispatcher ui, FakeSquad squad)
        {
            var id = SessionId.New();
            var manager = new FakeSessionManager();
            manager.Seed(FakeSessionManager.Info(id, workingDirectory: "/work/hosted"));
            var time = new Workbench.Tests.Fakes.ManualTimeProvider();
            Manager = manager;
            Time = time;
            Id = id;
            _feed = new SessionFeed(manager, ui, time);
            var navigator = new Navigator();
            var broker = new ApprovalBroker();
            _list = new NeedsYouList(manager, broker);
            _needsYou = new NeedsYouFeed(_list, broker, manager, navigator, ui);
            // Built the way the app builds it: the real detail-screen factory, over the real Squad tab
            // factory, with the recording fake behind both. So whatever either factory runs while it
            // builds the screen is recorded, and a read there fails the "only detection" asserts.
            var tabs = new SquadTabViewModelFactory(squad, squad, squad, squad.Hosts, squad, squad, squad, ui);
            var factory = new SessionDetailViewModelFactory(
                _feed, manager, navigator, ui, _needsYou, new FakeGitContextReader(), InfoTabs.Runtime, new RecordingFolderLauncher(), new ErrorSurface(), tabs);
            Detail = factory.Create(id);

            // The feed lists the seeded session at once, so building the screen starts detection.
            // Wait for that task itself, and fail here if it never started or did not succeed.
            Assert.True(Detail.Squad.DetectionStarted, "building the detail screen did not start detection");
            SquadTabs.Settle(ui, Detail.Squad.Detection);
            Assert.True(Detail.Squad.Detection.IsCompletedSuccessfully, "detection did not complete successfully");
        }

        public SessionDetailViewModel Detail { get; }

        public FakeSessionManager Manager { get; }

        public Workbench.Tests.Fakes.ManualTimeProvider Time { get; }

        public SessionId Id { get; }

        public void Dispose()
        {
            Detail.Dispose();
            _needsYou.Dispose();
            _list.Dispose();
            _feed.Dispose();
        }
    }

    private static Window Show(SquadTabViewModel vm)
    {
        var window = new Window { Width = 900, Height = 700, Content = new SquadTabView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static List<string> VisibleTexts(Window window) =>
        [.. window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsEffectivelyVisible && block.Text is not null).Select(block => block.Text!)];

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window.GetLogicalDescendants().OfType<T>().FirstOrDefault(control => control.Name == name)
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named {name}.");
}

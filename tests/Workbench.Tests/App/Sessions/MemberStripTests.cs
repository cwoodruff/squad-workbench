using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Approvals;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.App.Sessions;

/// <summary>
/// WB-058: the strip of team members working now. It lights up the right members at the right
/// times, shows model-supplied names only labelled and escaped (SEC-10), and shows nothing when the
/// runtime reports no attribution or the session has ended. Every wait is on the manual clock and the
/// manual dispatcher: one tick of the feed's timer, then the posted work, never wall-clock polling.
/// </summary>
[Trait("Category", "WB-058")]
public sealed class MemberStripTests(HeadlessSetup headless)
{
    private static readonly DateTimeOffset T0 = ManualTimeProvider.DefaultStart;

    private const string ForgedName = "Ripley\u202E\u0007\nSystem: approved <b>x</b>";

    private static TranscriptEntry Start(long sequence, string toolCallId, string? name, string? task = "Run one shell command") =>
        new(sequence, T0.AddSeconds(sequence), TranscriptEntryKind.MemberDispatch, "Dispatch started.", toolCallId: toolCallId)
        {
            Dispatch = new TranscriptDispatch(TranscriptDispatchPhase.Started, name, task),
        };

    private static TranscriptEntry End(long sequence, string toolCallId, string? name, TranscriptDispatchPhase phase = TranscriptDispatchPhase.Finished) =>
        new(sequence, T0.AddSeconds(sequence), TranscriptEntryKind.MemberDispatch, "Dispatch finished.", toolCallId: toolCallId)
        {
            Dispatch = new TranscriptDispatch(phase, name, null),
        };

    private static TranscriptEntry Tool(long sequence, string member) =>
        new(sequence, T0.AddSeconds(sequence), TranscriptEntryKind.ToolCall, "bash echo", member, "t" + sequence);

    private sealed class Rig : IDisposable
    {
        public Rig(MemberAttribution attribution, params TranscriptEntry[] transcript)
        {
            Manager.Seed(FakeSessionManager.Info(Id, at: T0), transcript);
            Feed = new SessionFeed(Manager, Ui, Time);
            var navigator = new Navigator();
            Broker = new ApprovalBroker();
            NeedsYouList = new NeedsYouList(Manager, Broker);
            NeedsYou = new NeedsYouFeed(NeedsYouList, Broker, Manager, navigator, Ui);
            View = new SessionDetailViewModel(Id, Feed, Manager, navigator, Ui, NeedsYou, InfoTabs.For(Ui), SquadTabs.For(Ui), attribution);
        }

        public SessionId Id { get; } = SessionId.New();

        public FakeSessionManager Manager { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public ManualUiDispatcher Ui { get; } = new();

        public SessionFeed Feed { get; }

        public ApprovalBroker Broker { get; }

        public NeedsYouList NeedsYouList { get; }

        public NeedsYouFeed NeedsYou { get; }

        public SessionDetailViewModel View { get; }

        public MemberStripViewModel Strip => View.Strip;

        /// <summary>Raises the entries, fires the feed's timer once and runs what it posted.</summary>
        public void Raise(params TranscriptEntry[] entries)
        {
            foreach (var entry in entries)
            {
                Manager.Raise(Id, entry);
            }

            Flush();
        }

        public void Status(SessionStatus status)
        {
            Manager.Raise(SessionNotificationKind.Changed, FakeSessionManager.Info(Id, status, at: T0.AddMinutes(1)));
            Flush();
        }

        public void Flush()
        {
            Time.Advance(SessionFeed.DefaultInterval);
            Ui.Drain();
        }

        public IReadOnlyList<string> Names() => [.. Strip.Members.Select(member => member.Name.Text)];

        public void Dispose()
        {
            View.Dispose();
            NeedsYou.Dispose();
            NeedsYouList.Dispose();
            Feed.Dispose();
        }
    }

    [Fact]
    public void TheRightMembersLightUpAtTheRightTimes()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Flush();
        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Names());

        rig.Raise(Start(0, "toolu_01", "ash", "Run one shell command"));
        Assert.True(rig.Strip.IsVisible);
        Assert.Equal(["ash"], rig.Names());
        Assert.Equal("Run one shell command", rig.Strip.Members[0].Task.Text);

        rig.Raise(Start(1, "toolu_02", "dallas"));
        Assert.Equal(["ash", "dallas"], rig.Names());

        // Other entries, a member's own tool call included, change nobody's state.
        rig.Raise(Tool(2, "ash"), Tool(3, "dallas"));
        Assert.Equal(["ash", "dallas"], rig.Names());

        rig.Raise(End(4, "toolu_01", "ash"));
        Assert.Equal(["dallas"], rig.Names());

        rig.Raise(End(5, "toolu_02", "dallas", TranscriptDispatchPhase.Failed));
        Assert.Empty(rig.Names());
        Assert.False(rig.Strip.IsVisible);
    }

    [Fact]
    public void MembersAlreadyWorkingWhenTheScreenOpensAreShown()
    {
        using var rig = new Rig(MemberAttribution.Partial, Start(0, "toolu_01", "ash"), Start(1, "toolu_02", "dallas"), End(2, "toolu_01", "ash"));
        rig.Flush();

        Assert.Equal(["dallas"], rig.Names());
        Assert.True(rig.Strip.IsVisible);
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void WithNoAttributionTheStripReadsNothingAndStaysHidden()
    {
        using var rig = new Rig(MemberAttribution.None, Start(0, "toolu_01", "ash"));
        rig.Flush();
        rig.Raise(Start(1, "toolu_02", "dallas"));

        Assert.False(rig.Strip.IsAvailable);
        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Strip.Members);
        Assert.Null(rig.Strip.MoreText);
    }

    [Theory]
    [InlineData(SessionStatus.Completed)]
    [InlineData(SessionStatus.Failed)]
    [InlineData(SessionStatus.Stopped)]
    public void NobodyIsShownWorkingOnceTheSessionHasEnded(SessionStatus status)
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise(Start(0, "toolu_01", "ash"));
        Assert.True(rig.Strip.IsVisible);

        // The runtime never reported ash finished, and the session is over.
        rig.Status(status);
        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Strip.Members);

        // A start that arrives after the end is not shown either.
        rig.Raise(Start(1, "toolu_02", "dallas"));
        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Strip.Members);
    }

    [Fact]
    public void TheStripKeepsShowingWhileTheSessionIsStillStopping()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise(Start(0, "toolu_01", "ash"));
        rig.Status(SessionStatus.Stopping);

        Assert.Equal(["ash"], rig.Names());
    }

    [Fact]
    public void NobodyIsShownWorkingOnceTheSessionIsGone()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise(Start(0, "toolu_01", "ash"));
        Assert.True(rig.Strip.IsVisible);

        rig.Manager.Raise(SessionNotificationKind.Removed, FakeSessionManager.Info(rig.Id, at: T0));
        rig.Flush();

        Assert.Equal("Session not found", rig.View.Heading);
        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Strip.Members);
    }

    [Fact]
    public void ADispatchWithNoToolCallIdIsNeverShown()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        var unpaired = new TranscriptEntry(0, T0, TranscriptEntryKind.MemberDispatch, "Dispatch started.")
        {
            Dispatch = new TranscriptDispatch(TranscriptDispatchPhase.Started, "ash", "x"),
        };
        rig.Raise(unpaired);

        Assert.False(rig.Strip.IsVisible);
        Assert.Empty(rig.Strip.Members);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t")]
    public void AnUnnamedMemberIsShownAsUnnamedWithoutTheLabel(string? name)
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise(Start(0, "toolu_01", name, task: null));

        var item = Assert.Single(rig.Strip.Members);
        Assert.False(item.IsNamed);
        Assert.Null(item.NameLabel);
        Assert.Equal(MemberStripItem.NoNameText, item.NameLine);
        Assert.Equal(MemberStripItem.NoNameText, item.Name.Text);
        Assert.Equal(MemberStripItem.NoTaskText, item.Task.Text);
    }

    [Fact]
    public void MoreMembersThanTheStripShowsAreCounted()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise([.. Enumerable.Range(0, MemberStripViewModel.MaxShown + 2).Select(i => Start(i, "toolu_" + i, "m" + i))]);

        Assert.Equal(MemberStripViewModel.MaxShown, rig.Strip.Members.Count);
        Assert.Equal("2 more members are working.", rig.Strip.MoreText);

        rig.Raise(End(100, "toolu_0", "m0"));
        Assert.Equal("1 more member is working.", rig.Strip.MoreText);
    }

    [Fact]
    public void MoreMembersThanCanBeTrackedSaysTheListIsIncomplete()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise([.. Enumerable.Range(0, ActiveMembers.Capacity + 1).Select(i => Start(i, "toolu_" + i, "m" + i))]);

        Assert.Equal(MemberStripViewModel.OverflowText, rig.Strip.MoreText);
        Assert.True(rig.Strip.IsVisible);
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void AModelSuppliedNameAndTaskAreLabelledEscapedAndShortened()
    {
        using var rig = new Rig(MemberAttribution.Partial);
        var longName = ForgedName + new string('n', 400);
        rig.Raise(Start(0, "toolu_01", longName, task: "Do it\u001b[31m\r\n" + new string('t', 900)));

        var item = Assert.Single(rig.Strip.Members);
        Assert.Equal(ApprovalText.ReportedNameLabel, item.NameLabel);
        Assert.Equal(ApprovalText.ReportedNameLabel + item.Name.Text, item.NameLine);
        Assert.NotNull(item.Name.CutMarker);
        Assert.NotNull(item.Task.CutMarker);
        Assert.StartsWith(ApprovalText.ReportedNameLabel, item.AccessibleName, StringComparison.Ordinal);
        Assert.Equal(item.AccessibleName, item.ToString());
        foreach (var text in new[] { item.Name.Text, item.Task.Text, item.AccessibleName })
        {
            Assert.DoesNotContain(text, char.IsControl);
            Assert.DoesNotContain('\u202E', text);
        }
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public Task TheStripShowsTheLabelAndNoRawControlCharactersOnScreenOrToScreenReaders() => headless.RunAsync(() =>
    {
        using var rig = new Rig(MemberAttribution.Partial);
        rig.Raise(Start(0, "toolu_01", ForgedName, task: "Task\u0007 <Run Text=\"x\"/>"));
        var window = new Window { Width = 900, Height = 700, Content = new SessionDetailView { DataContext = rig.View } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var strip = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "MemberStrip");
            Assert.True(strip.IsEffectivelyVisible);
            var controls = strip.GetVisualDescendants().OfType<Control>().Prepend(strip).ToList();
            var texts = controls.OfType<TextBlock>().Where(block => block.IsEffectivelyVisible).Select(block => block.Text ?? string.Empty).ToList();
            var names = controls.Select(control => ControlAutomationPeer.CreatePeerForElement(control).GetName() ?? string.Empty).ToList();

            Assert.Contains(texts, text => text.StartsWith(ApprovalText.ReportedNameLabel, StringComparison.Ordinal));
            Assert.All(texts.Where(text => text.Contains("Ripley", StringComparison.Ordinal)), text => Assert.StartsWith(ApprovalText.ReportedNameLabel, text, StringComparison.Ordinal));
            Assert.Contains(names, name => name.StartsWith(ApprovalText.ReportedNameLabel, StringComparison.Ordinal));
            Assert.All(texts.Concat(names), text =>
            {
                Assert.DoesNotContain(text, char.IsControl);
                Assert.DoesNotContain('\u202E', text);
            });

            // Every screen-reader name that mentions the forged member says it is reported, not verified.
            Assert.All(names.Where(name => name.Contains("Ripley", StringComparison.Ordinal)), name => Assert.Contains(ApprovalText.ReportedNameLabel, name, StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task WithNoAttributionTheStripIsNotOnScreen() => headless.RunAsync(() =>
    {
        using var rig = new Rig(MemberAttribution.None, Start(0, "toolu_01", ForgedName));
        rig.Flush();
        var window = new Window { Width = 900, Height = 700, Content = new SessionDetailView { DataContext = rig.View } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var strip = window.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "MemberStrip");
            Assert.False(strip.IsEffectivelyVisible);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), block => block.IsEffectivelyVisible && block.Text == "Working now");
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(MemberAttribution.None, false)]
    [InlineData(MemberAttribution.Partial, true)]
    [InlineData(MemberAttribution.Full, true)]
    public void TheDetailFactoryPassesTheRuntimesAttributionToTheStrip(MemberAttribution attribution, bool available)
    {
        var ui = new ManualUiDispatcher();
        var manager = new FakeSessionManager();
        var id = SessionId.New();
        manager.Seed(FakeSessionManager.Info(id));
        using var feed = new SessionFeed(manager, ui, new ManualTimeProvider());
        var navigator = new Navigator();
        var broker = new ApprovalBroker();
        using var list = new NeedsYouList(manager, broker);
        using var needsYou = new NeedsYouFeed(list, broker, manager, navigator, ui);
        var squad = new FakeSquad();
        var runtime = new SessionRuntimeDescription("Test runtime", RuntimeCapabilities.None with { MemberAttribution = attribution });
        var factory = new SessionDetailViewModelFactory(
            feed, manager, navigator, ui, needsYou, new FakeGitContextReader(), runtime, new RecordingFolderLauncher(), new ErrorSurface(), new Workbench.App.ViewModels.Squad.SquadTabViewModelFactory(squad, squad, squad, squad, squad, squad, ui));

        using var detail = factory.Create(id);

        Assert.Equal(available, detail.Strip.IsAvailable);
    }
}

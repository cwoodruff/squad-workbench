using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Behaviors;
using Workbench.App.Services;
using Workbench.App.Sessions;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.App.Sessions;

/// <summary>WB-033 acceptance: live transcript as literal text, virtualized, tail-follow, Stop with confirmation.</summary>
public sealed class SessionDetailTests(HeadlessSetup headless)
{
    private static readonly DateTimeOffset T0 = ManualTimeProvider.DefaultStart;

    private static TranscriptEntry Entry(long sequence, string? text = null, TranscriptEntryKind kind = TranscriptEntryKind.Assistant, string? member = null) =>
        new(sequence, T0.AddSeconds(sequence), kind, text ?? $"entry {sequence}", member);

    private sealed class Rig : IDisposable
    {
        public Rig(SessionId id, params TranscriptEntry[] transcript)
        {
            Id = id;
            Manager.Seed(FakeSessionManager.Info(id, at: T0), transcript);
            Feed = new SessionFeed(Manager, Ui, Time);
            Navigator = new Navigator();
            Broker = new Workbench.Core.Approvals.ApprovalBroker();
            NeedsYouList = new NeedsYouList(Manager, Broker);
            NeedsYou = new Workbench.App.Approvals.NeedsYouFeed(NeedsYouList, Broker, Manager, Navigator, Ui);
            View = new SessionDetailViewModel(id, Feed, Manager, Navigator, Ui, NeedsYou, InfoTabs.For(Ui));
        }

        public SessionId Id { get; }

        public FakeSessionManager Manager { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public ManualUiDispatcher Ui { get; } = new();

        public SessionFeed Feed { get; }

        public Navigator Navigator { get; }

        public Workbench.Core.Approvals.ApprovalBroker Broker { get; }

        public NeedsYouList NeedsYouList { get; }

        public Workbench.App.Approvals.NeedsYouFeed NeedsYou { get; }

        public SessionDetailViewModel View { get; }

        /// <summary>Runs the feed until it has applied everything.</summary>
        public void Pump()
        {
            for (var i = 0; i < 200; i++)
            {
                Time.Advance(SessionFeed.DefaultInterval);
                Ui.Drain();
            }
        }

        public void Dispose()
        {
            View.Dispose();
            NeedsYou.Dispose();
            NeedsYouList.Dispose();
            Feed.Dispose();
        }
    }

    private static Window Show(SessionDetailViewModel vm)
    {
        var window = new Window { Width = 800, Height = 600, Content = new SessionDetailView { DataContext = vm } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static readonly string[] MarkupTexts =
    [
            "<b>bold</b> <Run Text=\"x\"/>",
            "[red]not a style[/red] **not bold** `code`",
            "{Binding Foo} {x:Null} {}",
            "&amp; &lt;tag&gt; \\n \\u0041",
            "a\r\nsecond line <script>alert(1)</script>",
            ];

    [Fact]
    [Trait("Security", "SEC-10")]
    public Task MarkupCharactersAreShownLiterally() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New(), [.. MarkupTexts.Select((t, i) => Entry(i, t))]);
        rig.Pump();
        var window = Show(rig.View);
        try
        {
            var shown = window.GetVisualDescendants().OfType<TextBlock>()
                .Where(block => block.Text is not null && Array.IndexOf(MarkupTexts, block.Text) >= 0)
                .ToList();

            Assert.Equal(MarkupTexts.Length, shown.Count);
            Assert.All(shown, block => Assert.True(block.Inlines is null || block.Inlines.Count == 0, "text was turned into inlines"));
            Assert.Equal(MarkupTexts, shown.Select(block => block.Text));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task EachKindHasItsOwnLabelAndToolTrafficIsMonospace() => headless.RunAsync(() =>
    {
        TranscriptEntry[] entries =
        [
            Entry(0, kind: TranscriptEntryKind.User),
            Entry(1, kind: TranscriptEntryKind.Assistant),
            Entry(2, kind: TranscriptEntryKind.ToolCall),
            Entry(3, kind: TranscriptEntryKind.ToolResult),
            Entry(4, kind: TranscriptEntryKind.System),
            Entry(5, kind: TranscriptEntryKind.MemberDispatch, member: "Ripley"),
        ];
        using var rig = new Rig(SessionId.New(), entries);
        rig.Pump();
        var window = Show(rig.View);
        try
        {
            var labels = entries.Select(TranscriptStyle.Label).ToList();
            Assert.Equal(6, labels.Distinct().Count());
            Assert.Contains("Ripley", labels[5], StringComparison.Ordinal);
            var blocks = window.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.All(labels, label => Assert.Contains(blocks, block => block.Text == label));

            var tool = blocks.Single(block => block.Text == "entry 2");
            var plain = blocks.Single(block => block.Text == "entry 1");
            Assert.NotEqual(plain.FontFamily, tool.FontFamily);
            Assert.NotEqual(TranscriptStyle.Foreground(entries[0]), TranscriptStyle.Foreground(entries[2]));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task FiftyThousandEntriesAreVirtualized() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New(), [.. Enumerable.Range(0, 50_000).Select(i => Entry(i))]);
        rig.Pump();
        Assert.Equal(50_000, rig.View.Entries.Count);

        var window = Show(rig.View);
        try
        {
            var list = window.FindDescendantOfType<ListBox>()!;
            var realized = list.GetRealizedContainers().Count();
            Assert.InRange(realized, 1, 200);

            // Jumping across the whole list stays quick because only the visible rows are built.
            var timer = Stopwatch.StartNew();
            for (var step = 0; step < 50; step++)
            {
                list.Scroll!.Offset = new Vector(0, step * 4_000);
                Dispatcher.UIThread.RunJobs();
            }

            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), $"scrolling took {timer.Elapsed}");
            Assert.InRange(list.GetRealizedContainers().Count(), 1, 200);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task TheTranscriptFollowsTheTailUntilTheUserScrollsUp() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New(), [.. Enumerable.Range(0, 300).Select(i => Entry(i))]);
        rig.Pump();
        var window = Show(rig.View);
        try
        {
            var list = window.FindDescendantOfType<ListBox>()!;
            var viewer = (ScrollViewer)list.Scroll!;
            Dispatcher.UIThread.RunJobs();
            Assert.True(rig.View.IsFollowingTail);
            Assert.True(AtBottom(viewer), "initial load did not reach the end");

            for (var i = 300; i < 330; i++)
            {
                rig.Manager.Raise(rig.Id, Entry(i));
            }

            rig.Pump();
            Dispatcher.UIThread.RunJobs();
            Assert.True(AtBottom(viewer), "following did not keep the end in view");

            viewer.Offset = new Vector(0, viewer.Offset.Y / 2);
            Dispatcher.UIThread.RunJobs();
            Assert.False(rig.View.IsFollowingTail);
            var held = viewer.Offset.Y;

            for (var i = 330; i < 360; i++)
            {
                rig.Manager.Raise(rig.Id, Entry(i));
            }

            rig.Pump();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(held, viewer.Offset.Y);
            Assert.False(rig.View.IsFollowingTail);

            rig.View.FollowTailCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(AtBottom(viewer), "Jump to latest did not reach the end");
            Assert.True(rig.View.IsFollowingTail);
        }
        finally
        {
            window.Close();
        }
    });

    private static bool AtBottom(ScrollViewer viewer) => viewer.Offset.Y + viewer.Viewport.Height >= viewer.Extent.Height - 2;

    [Fact]
    public Task TailFollowIsAnAttachedBehaviourNotViewCode() => headless.RunAsync(() =>
    {
        var list = new ListBox();
        Assert.True(TailFollow.GetIsFollowing(list));
        TailFollow.SetIsEnabled(list, true);
        Assert.True(TailFollow.GetIsEnabled(list));
    });

    [Fact]
    public Task StopAsksFirstThenEndsTheSessionAndShowsTheFinalState() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New(), Entry(0));
        rig.Pump();
        var window = Show(rig.View);
        try
        {
            Assert.True(rig.View.CanStop);
            rig.View.StopCommand.Execute(null);
            Assert.True(rig.View.IsConfirmingStop);
            Assert.Empty(rig.Manager.Stopped);
            Assert.True(window.FindDescendantOfType<SessionDetailView>()!.FindControl<Border>("StopConfirmation")!.IsEffectivelyVisible);

            rig.View.KeepRunningCommand.Execute(null);
            Assert.False(rig.View.IsConfirmingStop);
            Assert.Empty(rig.Manager.Stopped);

            rig.View.StopCommand.Execute(null);
            rig.View.ConfirmStopCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([rig.Id], rig.Manager.Stopped);

            // The fake manager ends the session itself, as the real one does.
            rig.Pump();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Stopped", rig.View.StatusText);
            Assert.Contains("Stopped by you", rig.View.FinalText, StringComparison.Ordinal);
            Assert.False(rig.View.CanStop);
            var view = window.FindDescendantOfType<SessionDetailView>()!;
            Assert.False(view.FindControl<Button>("StopButton")!.IsEffectivelyVisible);
            Assert.True(view.FindControl<TextBlock>("Final")!.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task AStopFailureIsShown() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New());
        rig.Manager.StopFailure = new InvalidOperationException("the process would not end");
        rig.View.StopCommand.Execute(null);
        rig.View.ConfirmStopCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("would not end", rig.View.StopError, StringComparison.Ordinal);
    });

    [Fact]
    public Task SquadAndInfoTabsExistAndAreEmptyForNow() => headless.RunAsync(() =>
    {
        using var rig = new Rig(SessionId.New());
        var window = Show(rig.View);
        try
        {
            var tabs = window.FindDescendantOfType<TabControl>()!;
            Assert.Equal(["Transcript", "Squad", "Info"], tabs.Items.OfType<TabItem>().Select(tab => tab.Header));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task EntriesArriveLiveAndTheFeedIsReleasedWhenTheScreenCloses() => headless.RunAsync(() =>
    {
        var rig = new Rig(SessionId.New(), Entry(0));
        rig.Pump();
        rig.Manager.Raise(rig.Id, Entry(1, "streamed"));
        rig.Pump();
        Assert.Equal(["entry 0", "streamed"], rig.View.Entries.Select(e => e.Text));

        rig.View.Dispose();
        rig.Manager.Raise(rig.Id, Entry(2));
        rig.Pump();
        Assert.Equal(2, rig.View.Entries.Count);
        rig.Feed.Dispose();
    });
}

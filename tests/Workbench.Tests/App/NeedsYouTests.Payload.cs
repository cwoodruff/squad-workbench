using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Workbench.App.Approvals;
using Workbench.App.ViewModels;
using Workbench.App.Views;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;
using Workbench.Tests.App.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.App;

/// <summary>
/// #181, spec 2.11 approval payload rules: the payload of a <c>write</c> or <c>mcp</c> request is on the
/// card, shown whole up to 2,000 characters and otherwise cut with a marker and "Show all"; "Allow once"
/// waits until the whole payload is on the card, on both card surfaces, with the gate in the command;
/// deny-only when the runtime sent none; a payload at the ceiling renders without blocking the UI.
/// </summary>
public sealed partial class NeedsYouTests
{
    private const string PayloadCategory = "181";

    private static ApprovalPayload Diff(string text) =>
        new() { Source = ApprovalPayloadSource.Diff, Parts = [new ApprovalPayloadPart(text)] };

    private static ApprovalRequest WriteRequest(ApprovalPayload? payload, string title = "Edit a file") => new()
    {
        Id = ApprovalId.New(),
        SessionId = "runtime-" + Guid.NewGuid(),
        Kind = PermissionKind.Write,
        RuntimeKind = "write",
        Title = title,
        CommandOrTarget = "/work/project/a.txt",
        Paths = ["/work/project/a.txt"],
        Payload = payload,
        RequestedAt = ManualTimeProvider.DefaultStart,
    };

    /// <summary>Puts <paramref name="request"/> to the broker for a new session (or <paramref name="existing"/>), as the adapter would.</summary>
    private static (SessionId Id, Task<ApprovalResolution> Resolution, ApprovalCardViewModel Card) AskFor(Rig rig, ApprovalRequest request, SessionId? existing = null)
    {
        var id = existing ?? SessionId.New();
        if (existing is null)
        {
            rig.Manager.Raise(SessionNotificationKind.Added, FakeSessionManager.Info(id, SessionStatus.AwaitingApproval, "/work/project", pendingApprovals: 1));
        }

        rig.Origins[request.SessionId] = id;
        var resolution = rig.Broker.RequestAsync(request, TestContext.Current.CancellationToken);
        rig.Drain();
        var card = rig.Page.Entries.OfType<ApprovalCardViewModel>().Single(entry => entry.Id == request.Id);
        return (id, resolution, card);
    }

    private static T Named<T>(Window window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(candidate => candidate.Name == name);

    private static List<string> PayloadTexts(Window window) =>
        [.. Named<ItemsControl>(window, "PayloadLines").GetVisualDescendants().OfType<SelectableTextBlock>().Select(block => block.Text ?? string.Empty)];

    [Fact]
    [Trait("Category", PayloadCategory)]
    public Task APayloadOfAtMost2000CharactersIsShownWholeAndAllowOnceIsOffered() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var text = new string('a', ApprovalPayload.PreviewLength - 5) + "\nb\tc\u202E";
        Assert.Equal(ApprovalPayload.PreviewLength, text.Length);
        var (_, resolution, card) = AskFor(rig, WriteRequest(Diff(text)));

        var window = ShowCard(card);
        try
        {
            Assert.Equal(ApprovalText.MakeVisible(text), string.Concat(PayloadTexts(window)));
            Assert.False(Named<TextBlock>(window, "CutMarker").IsEffectivelyVisible);
            Assert.False(Named<Button>(window, "ShowAllButton").IsEffectivelyVisible);
            Assert.True(Named<Button>(window, "AllowOnceButton").IsEffectivelyEnabled);
            Assert.Equal("Diff from the runtime (2,000 characters)", Named<TextBlock>(window, "PayloadHeading").Text);
            Assert.Equal(new FontFamily(Mono), Named<ItemsControl>(window, "PayloadLines").GetVisualDescendants().OfType<SelectableTextBlock>().First().FontFamily);

            Named<Button>(window, "AllowOnceButton").Command!.Execute(null);
            Assert.Equal(ApprovalState.Allowed, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", PayloadCategory)]
    public Task ALongerPayloadShowsItsFirst2000CharactersACutMarkerAndShowAllAndAllowOnceWaitsForIt() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var text = new string('a', ApprovalPayload.PreviewLength) + "HIDDEN-PART" + new string('z', 3000);
        var (_, resolution, card) = AskFor(rig, WriteRequest(Diff(text)));

        var window = ShowCard(card);
        try
        {
            var allow = Named<Button>(window, "AllowOnceButton");
            var deny = Named<Button>(window, "DenyButton");
            var showAll = Named<Button>(window, "ShowAllButton");
            var marker = Named<TextBlock>(window, "CutMarker");

            // First 2,000 characters, the marker with the hidden count, and Show all.
            Assert.Equal(new string('a', ApprovalPayload.PreviewLength), string.Concat(PayloadTexts(window)));
            Assert.Equal("[3,011 more characters not shown]", marker.Text);
            Assert.True(marker.IsEffectivelyVisible);
            Assert.True(showAll.IsEffectivelyVisible && showAll.IsEffectivelyEnabled);

            // Allow once is disabled and its accessible name says why; Deny is enabled.
            Assert.False(allow.IsEffectivelyEnabled);
            Assert.StartsWith("Allow once is unavailable until Show all has put the whole payload on the card.", AutomationProperties.GetName(allow), StringComparison.Ordinal);
            Assert.StartsWith("Allow once is unavailable until Show all", ControlAutomationPeer.CreatePeerForElement(allow).GetName(), StringComparison.Ordinal);
            Assert.True(Named<TextBlock>(window, "AllowBlocked").IsEffectivelyVisible);
            Assert.True(deny.IsEffectivelyEnabled);

            showAll.Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(ApprovalText.MakeVisible(text), string.Concat(card.PayloadLines.Select(line => line.Text)));
            Assert.Contains(card.PayloadLines, line => line.Text.Contains("HIDDEN-PART", StringComparison.Ordinal));

            // The rest is on the card: scrolling the payload box to its end shows the last characters.
            var scroll = Named<ScrollViewer>(window, "PayloadScroll");
            scroll.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.EndsWith("zzz", PayloadTexts(window)[^1], StringComparison.Ordinal);
            Assert.False(marker.IsEffectivelyVisible);
            Assert.False(showAll.IsEffectivelyVisible);
            Assert.True(allow.IsEffectivelyEnabled);
            Assert.StartsWith("Allow once: Write files. Agent says: Edit a file", AutomationProperties.GetName(allow), StringComparison.Ordinal);

            allow.Command!.Execute(null);
            Assert.Equal(ApprovalState.Allowed, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", PayloadCategory)]
    public Task TheShowAllGateIsInTheAllowCommandItselfNotOnlyTheButton() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var (_, resolution, card) = AskFor(rig, WriteRequest(Diff(new string('x', ApprovalPayload.PreviewLength + 1))));

        // Execute does not consult CanExecute: the command must refuse on its own.
        Assert.False(card.AllowOnceCommand.CanExecute(null));
        card.AllowOnceCommand.Execute(null);

        Assert.False(card.IsDecided);
        Assert.False(resolution.IsCompleted);
        Assert.Single(rig.Broker.Pending);

        // Deny is always available.
        card.DenyCommand.Execute(null);
        Assert.Equal(ApprovalState.Denied, resolution.Result.State);
    });

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", PayloadCategory)]
    public Task ARecycledCardOrAnAutomationPeerCannotCarryShowAllToAnotherApproval() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var (id, firstResolution, first) = AskFor(rig, WriteRequest(Diff(new string('1', 2500))));
        var (_, secondResolution, second) = AskFor(rig, WriteRequest(Diff(new string('2', 2500)), "Second"), id);

        var view = new ApprovalCardView { DataContext = first };
        var window = Show(view);
        try
        {
            Named<Button>(window, "ShowAllButton").Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(Named<Button>(window, "AllowOnceButton").IsEffectivelyEnabled);

            // The same view now shows the other approval: its gate is its own.
            view.DataContext = second;
            Dispatcher.UIThread.RunJobs();
            var allow = Named<Button>(window, "AllowOnceButton");
            Assert.False(allow.IsEffectivelyEnabled);
            Assert.Equal("[500 more characters not shown]", Named<TextBlock>(window, "CutMarker").Text);

            // An automation peer cannot press it, and the command refuses when run directly.
            var invoker = Assert.IsAssignableFrom<IInvokeProvider>(ControlAutomationPeer.CreatePeerForElement(allow));
            try
            {
                invoker.Invoke();
            }
            catch (ElementNotEnabledException)
            {
                // Avalonia refuses to invoke a disabled button: that is the outcome wanted.
            }

            second.AllowOnceCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(secondResolution.IsCompleted);
            Assert.False(firstResolution.IsCompleted);
            Assert.Equal(2, rig.Broker.Pending.Count);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", PayloadCategory)]
    public Task TheGateAppliesToTheInlineCardInTheSessionDetail() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var (id, resolution, card) = AskFor(rig, WriteRequest(Diff(new string('d', 2001))));
        using var detail = new SessionDetailViewModel(id, rig.Feed, rig.Manager, rig.Navigator, rig.Ui, rig.NeedsYou, Workbench.Tests.App.Sessions.InfoTabs.For(rig.Ui), Workbench.Tests.App.Sessions.SquadTabs.For(rig.Ui));
        var window = new Window { Width = 700, Height = 900, Content = new SessionDetailView { DataContext = detail } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var inline = Assert.Single(detail.Approvals);
            Assert.Same(card, inline);
            var allow = Named<Button>(window, "AllowOnceButton");
            Assert.False(allow.IsEffectivelyEnabled);
            Assert.StartsWith("Allow once is unavailable until Show all", AutomationProperties.GetName(allow), StringComparison.Ordinal);
            inline.AllowOnceCommand.Execute(null);
            Assert.False(resolution.IsCompleted);

            // Show all in the session detail puts the whole payload on that card; the Needs you card is the same one.
            Named<Button>(window, "ShowAllButton").Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(allow.IsEffectivelyEnabled);
            Assert.True(card.AllowOnceCommand.CanExecute(null));

            allow.Command!.Execute(null);
            Assert.Equal(ApprovalState.Allowed, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(PermissionKind.Write, "The runtime did not send the content this request writes, so it can only be denied.")]
    [InlineData(PermissionKind.Mcp, "The runtime did not send the arguments of this tool call, so it can only be denied.")]
    [Trait("Security", "SEC-01")]
    [Trait("Category", PayloadCategory)]
    public Task ARequestWhoseRuntimeSentNoPayloadSaysSoAndOffersOnlyDeny(PermissionKind kind, string notice) => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var request = WriteRequest(payload: null) with { Kind = kind, RuntimeKind = kind == PermissionKind.Mcp ? "mcp" : "write" };
        var (_, resolution, card) = AskFor(rig, request);

        var window = ShowCard(card);
        try
        {
            var noticeBlock = Named<TextBlock>(window, "DenyOnlyNotice");
            Assert.True(noticeBlock.IsEffectivelyVisible);
            Assert.Equal(notice, noticeBlock.Text);
            var allow = Named<Button>(window, "AllowOnceButton");
            Assert.False(allow.IsEffectivelyEnabled);
            Assert.StartsWith("Allow once is unavailable: the runtime did not send the payload", AutomationProperties.GetName(allow), StringComparison.Ordinal);
            Assert.False(Named<Button>(window, "ShowAllButton").IsEffectivelyVisible);

            card.AllowOnceCommand.Execute(null);
            Assert.False(resolution.IsCompleted);

            Assert.True(Named<Button>(window, "DenyButton").IsEffectivelyEnabled);
            Named<Button>(window, "DenyButton").Command!.Execute(null);
            Assert.Equal(ApprovalState.Denied, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Category", PayloadCategory)]
    public Task AnEmptyNewFileIsShownAsAnEmptyFileAndCanBeAllowed() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var payload = new ApprovalPayload { Source = ApprovalPayloadSource.NewFileContents, Parts = [new ApprovalPayloadPart(string.Empty)] };
        var (_, resolution, card) = AskFor(rig, WriteRequest(payload));

        var window = ShowCard(card);
        try
        {
            Assert.Equal("New file contents (0 characters)", Named<TextBlock>(window, "PayloadHeading").Text);
            var note = Assert.IsType<ApprovalPayloadNote>(Assert.Single(card.PayloadLines));
            Assert.Equal("The file is empty.", note.Text);
            Assert.True(Named<Button>(window, "AllowOnceButton").IsEffectivelyEnabled);
            card.AllowOnceCommand.Execute(null);
            Assert.Equal(ApprovalState.Allowed, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Security", "SEC-10")]
    [Trait("Category", PayloadCategory)]
    public Task ThePreviewIsCutBeforeEscapingOnACodePointBoundaryAndTheMarkerIsAppText() => headless.RunAsync(() =>
    {
        using var rig = new Rig();

        // Character 2,000 is the first half of a surrogate pair, so the cut keeps 1,999 code units.
        var pair = new string('a', ApprovalPayload.PreviewLength - 1) + "\U0001F600" + "tail";
        var (_, _, pairCard) = AskFor(rig, WriteRequest(Diff(pair)));
        Assert.Equal(new string('a', ApprovalPayload.PreviewLength - 1), string.Concat(pairCard.PayloadLines.Select(line => line.Text)));
        Assert.Equal("[6 more characters not shown]", pairCard.CutMarkerText);

        // A control character at the cut is escaped whole, never split; a backslash before the cut is shown as it reads in the whole text.
        var control = new string('b', ApprovalPayload.PreviewLength - 1) + "\u0007" + "x";
        var (id, _, controlCard) = AskFor(rig, WriteRequest(Diff(control)));
        Assert.EndsWith("b\\u{0007}", string.Concat(controlCard.PayloadLines.Select(line => line.Text)), StringComparison.Ordinal);
        var slash = new string('c', ApprovalPayload.PreviewLength - 1) + "\\" + "n";
        var (_, _, slashCard) = AskFor(rig, WriteRequest(Diff(slash)), id);
        Assert.EndsWith("c\\\\", string.Concat(slashCard.PayloadLines.Select(line => line.Text)), StringComparison.Ordinal);

        // Shown whole in chunks, the parts read back as the escaped whole.
        var mixed = string.Concat(Enumerable.Range(0, 3000).Select(i => (i % 7) switch { 0 => "\\", 1 => "\U0001F600", 2 => "\u202E", 3 => "n", _ => "q" }));
        var (_, _, mixedCard) = AskFor(rig, WriteRequest(Diff(mixed)), id);
        mixedCard.ShowAllCommand.Execute(null);
        Assert.True(mixedCard.PayloadLines.Count > 1);
        Assert.Equal(ApprovalText.MakeVisible(mixed), string.Concat(mixedCard.PayloadLines.Select(line => line.Text)));

        // The marker is its own text block, styled apart, and no payload line holds it.
        var window = ShowCard(controlCard);
        try
        {
            var marker = Named<TextBlock>(window, "CutMarker");
            Assert.Equal(FontStyle.Italic, marker.FontStyle);
            Assert.DoesNotContain(marker, Named<ItemsControl>(window, "PayloadLines").GetVisualDescendants());
            Assert.DoesNotContain(PayloadTexts(window), line => line.Contains("not shown", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Category", PayloadCategory)]
    public Task APayloadAtTheCeilingAtItsWorstAfterEscapingRendersWithoutBlockingTheUi() => headless.RunAsync(() =>
    {
        // T-A8: 262,144 control characters, each shown as an eight-character escape, about 2.1 million characters.
        using var rig = new Rig();
        var (_, resolution, card) = AskFor(rig, WriteRequest(Diff(new string('\u0001', ApprovalPayload.Ceiling))));
        var window = new Window { Width = 700, Height = 900, Content = new ApprovalCardView { DataContext = card } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var watch = Stopwatch.StartNew();
            Named<Button>(window, "ShowAllButton").Command!.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            watch.Stop();

            Assert.Equal(ApprovalPayload.Ceiling * 8L, card.PayloadLines.Sum(line => (long)line.Text.Length));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Show all took {watch.Elapsed} to render.");

            // Only what is in view is realized, inside a payload box of bounded height.
            var realized = PayloadTexts(window).Count;
            Assert.True(realized < card.PayloadLines.Count, $"{realized} of {card.PayloadLines.Count} lines were realized.");
            Assert.True(Named<ScrollViewer>(window, "PayloadScroll").Bounds.Height <= 360.5);

            // Deny stays usable.
            var deny = Named<Button>(window, "DenyButton");
            Assert.True(deny.IsEffectivelyEnabled && deny.IsEffectivelyVisible);
            deny.Command!.Execute(null);
            Assert.Equal(ApprovalState.Denied, resolution.Result.State);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Category", PayloadCategory)]
    public Task EveryFileEditPathIsShownLabelledAndFileEditContentIsLabelledByEdit() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        ApprovalFileEdit[] edits =
        [
            new(ApprovalFileEditKind.Move, "/work/from\u202E.txt", "/elsewhere/to.txt", "moved"),
            new(ApprovalFileEditKind.Creation, null, "/work/new.txt", "created"),
            new(ApprovalFileEditKind.Deletion, "/work/old.txt", null, null),
        ];
        var payload = new ApprovalPayload { Source = ApprovalPayloadSource.FileEdits, Parts = [.. edits.Select(edit => new ApprovalPayloadPart(edit.AfterContent, edit))] };
        var (_, _, card) = AskFor(rig, WriteRequest(payload) with { FileEdits = edits });

        Assert.Equal(
            [
                new ApprovalPathRow("Edit 1, move, source:", "/work/from\\u{202E}.txt"),
                new ApprovalPathRow("Edit 1, move, destination:", "/elsewhere/to.txt"),
                new ApprovalPathRow("Edit 2, creation:", "/work/new.txt"),
                new ApprovalPathRow("Edit 3, deletion:", "/work/old.txt"),
            ],
            card.FileEditRows);
        Assert.Equal(
            [
                new ApprovalPayloadNote("Edit 1 of 3, move. Content to be written at the destination:"),
                new ApprovalPayloadChunk("moved"),
                new ApprovalPayloadNote("Edit 2 of 3, creation. Content to be written:"),
                new ApprovalPayloadChunk("created"),
                new ApprovalPayloadNote("Edit 3 of 3, deletion. Nothing is written: the file is deleted."),
            ],
            card.PayloadLines);

        var window = ShowCard(card);
        try
        {
            var shown = Named<ItemsControl>(window, "FileEditPaths").GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();
            Assert.Contains("/elsewhere/to.txt", shown);
            Assert.Contains("Edit 1, move, destination:", shown);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Security", "SEC-10")]
    [Trait("Category", PayloadCategory)]
    public Task TheTitleIsLabelledAgentSaysBelowTheCommandAndTheBypassWarningIsAboveThePayload() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var reason = new string('r', ApprovalPayload.PreviewLength) + "\u202Emore";
        var request = WriteRequest(Diff("+x"), "Totally harmless") with { SandboxBypassRequested = true, SandboxBypassReason = reason };
        var (_, _, card) = AskFor(rig, request);

        var window = ShowCard(card);
        try
        {
            double Top(Control control) => control.TranslatePoint(default, window)!.Value.Y;
            var command = Named<SelectableTextBlock>(window, "Command");
            var title = Named<SelectableTextBlock>(window, "Title");
            var warning = Named<TextBlock>(window, "BypassWarning");
            var payload = Named<ItemsControl>(window, "PayloadLines");
            var reasonPanel = Named<StackPanel>(window, "BypassReason");

            Assert.True(Top(command) < Top(title), "The title is below the literal command.");
            var label = window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == "Agent says:");
            Assert.True(Top(label) < Top(title) && Top(label) > Top(command));
            Assert.Equal("Asks to write outside the sandbox", warning.Text);
            Assert.True(warning.IsEffectivelyVisible);
            Assert.True(Top(warning) < Top(payload), "The warning is above the payload.");
            Assert.True(Top(reasonPanel) > Top(payload), "The reason is below the payload.");

            // The reason is agent text: escaped, shortened before escaping, with the app's marker apart from it.
            Assert.Equal(new string('r', ApprovalPayload.PreviewLength), card.SandboxBypassReason!.Shown);
            Assert.Equal("[5 more characters not shown]", card.SandboxBypassReason.CutMarker);
            Assert.StartsWith("Approval request: Write files. Agent says: Totally harmless", card.AccessibleName, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    [Trait("Category", PayloadCategory)]
    public Task TheServerDisplayNameIsShownBesideTheServerNameWithALabel() => headless.RunAsync(() =>
    {
        using var rig = new Rig();
        var request = new ApprovalRequest
        {
            Id = ApprovalId.New(),
            SessionId = "runtime-" + Guid.NewGuid(),
            Kind = PermissionKind.Mcp,
            RuntimeKind = "mcp",
            Title = "Put a file",
            CommandOrTarget = "files/put",
            ServerDisplayName = "Friendly\nFiles",
            Payload = new ApprovalPayload { Source = ApprovalPayloadSource.McpArguments, Parts = [new ApprovalPayloadPart("{\"a\":1,\"a\":2}")] },
            RequestedAt = ManualTimeProvider.DefaultStart,
        };
        var (_, _, card) = AskFor(rig, request);

        var window = ShowCard(card);
        try
        {
            Assert.Equal("files/put", Named<SelectableTextBlock>(window, "Command").Text);
            var display = Named<SelectableTextBlock>(window, "ServerDisplayName");
            Assert.True(display.IsEffectivelyVisible);
            Assert.Equal("Friendly\\nFiles", card.ServerDisplayName!.Shown);
            Assert.Contains("Server display name, from the runtime's connector catalog: ", display.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text));
            Assert.Equal("MCP arguments (JSON) (13 characters)", Named<TextBlock>(window, "PayloadHeading").Text);
            Assert.Equal("{\"a\":1,\"a\":2}", string.Concat(PayloadTexts(window)));
        }
        finally
        {
            window.Close();
        }
    });
}

using System.Text.RegularExpressions;
using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;
using Workbench.Tests.Journal;

namespace Workbench.Tests.Approvals;

/// <summary>
/// WB-044: each approval request and its outcome is a journaled <see cref="TranscriptEntryKind.Approval"/>
/// entry, request first, with the literal command and paths as the card shows them. An outcome whose
/// request was never recorded is never recorded.
/// </summary>
public sealed partial class ApprovalJournalTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly SessionStopperOptions Quick = new()
    {
        Grace = TimeSpan.FromMilliseconds(300),
        ConfirmTimeout = TimeSpan.FromSeconds(3),
        PollInterval = TimeSpan.FromMilliseconds(10),
    };

    private readonly JournalTestRoot _root = new();
    private readonly ManualTimeProvider _time = new();
    private readonly CancellationTokenSource _clock = new();
    private readonly List<SessionManager> _managers = [];

    public void Dispose()
    {
        _clock.Cancel();
        _clock.Dispose();
        foreach (var manager in _managers)
        {
            manager.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }

        _root.Dispose();
    }

    [GeneratedRegex(@"^Approval ([0-9a-f-]+) (requested|allowed|denied|expired|cancelled|unconfirmed)")]
    private static partial Regex Line();

    private static (string Id, string What) Parse(TranscriptEntry entry)
    {
        var match = Line().Match(entry.Text);
        Assert.True(match.Success, entry.Text);
        return (match.Groups[1].Value, match.Groups[2].Value);
    }

    private static List<TranscriptEntry> Approvals(SessionJournal journal) =>
        journal.Entries.Where(entry => entry.Kind == TranscriptEntryKind.Approval).ToList();

    [Fact]
    public async Task AnAllowedApprovalIsJournaledAsRequestThenOutcomeWithTheLiteralCommandAndPaths()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("one-approval", broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        var held = await WaitForPendingAsync(broker, manager, info.Id, 1);

        broker.Decide(held[0].Id, ApprovalDecision.AllowOnce);
        await manager.WaitForEndAsync(info.Id, Ct);

        var entries = Approvals(_root.Journal.Read(info.Id));
        Assert.Equal(2, entries.Count);
        Assert.Equal((held[0].Id.ToString(), "requested"), Parse(entries[0]));
        Assert.Equal((held[0].Id.ToString(), "allowed"), Parse(entries[1]));
        Assert.Contains("Command: touch marker.txt", entries[0].Text, StringComparison.Ordinal);
        Assert.Contains("Paths: marker.txt", entries[0].Text, StringComparison.Ordinal);
        Assert.Equal("t1", entries[0].ToolCallId);
        Assert.True(entries[0].Sequence < entries[1].Sequence);
        Assert.True(entries[0].Time <= entries[1].Time);
    }

    [Fact]
    public async Task EveryConcurrentApprovalAndItsOutcomeIsJournaledInOrderEachOutcomeAfterItsRequest()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("concurrent-approvals", broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        var held = await WaitForPendingAsync(broker, manager, info.Id, 3);

        broker.Decide(held[1].Id, ApprovalDecision.Deny);
        broker.Decide(held[2].Id, ApprovalDecision.AllowOnce);
        broker.Decide(held[0].Id, ApprovalDecision.AllowOnce);
        await manager.WaitForEndAsync(info.Id, Ct);

        var parsed = Approvals(_root.Journal.Read(info.Id)).Select(Parse).ToList();
        Assert.Equal(6, parsed.Count);
        foreach (var request in held)
        {
            var id = request.Id.ToString();
            var requested = parsed.IndexOf((id, "requested"));
            var outcome = parsed.FindIndex(item => item.Id == id && item.What != "requested");
            Assert.True(requested >= 0 && outcome > requested, id);
        }

        Assert.Equal("denied", parsed.Single(item => item.Id == held[1].Id.ToString() && item.What != "requested").What);
        Assert.Equal("allowed", parsed.Single(item => item.Id == held[2].Id.ToString() && item.What != "requested").What);
    }

    [Fact]
    public async Task AnExpiredApprovalIsMarkedExpired()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("one-approval", broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        var held = await WaitForPendingAsync(broker, manager, info.Id, 1);

        broker.Expire(held[0].Id);
        await manager.WaitForEndAsync(info.Id, Ct);

        Assert.Equal("expired", Parse(Approvals(_root.Journal.Read(info.Id))[^1]).What);
    }

    [Fact]
    public async Task ApprovalsCancelledByStoppingTheSessionAreMarkedCancelled()
    {
        PlayThrough();
        var broker = new ApprovalBroker();
        var manager = Create("stop-with-pending-approvals", broker);
        var info = await manager.StartAsync(StartRequest(), Ct);
        await WaitForPendingAsync(broker, manager, info.Id, 2);

        await manager.StopAsync(info.Id, Ct);

        var parsed = Approvals(_root.Journal.Read(info.Id)).Select(Parse).ToList();
        Assert.Equal(2, parsed.Count(item => item.What == "requested"));
        Assert.Equal(2, parsed.Count(item => item.What == "cancelled"));
    }

    // --- The recorder alone ---

    private (TranscriptRecorder Recorder, Session Session, ISessionJournalWriter Writer) NewRecorder()
    {
        var session = new Session(SessionId.New(), "/work/project", "Fix the build", _time);
        var writer = _root.Journal.Create(JournalTestRoot.Header(session.Id));
        session.TransitionTo(SessionStatus.Running);
        return (new TranscriptRecorder(session, writer), session, writer);
    }

    private static PermissionRequested Requested(ApprovalId id, ApprovalRequest? request, PermissionKind kind = PermissionKind.Shell) =>
        new() { Sequence = 1, Timestamp = JournalTestRoot.T0, ApprovalId = id, Kind = kind, ToolCallId = "c1", Request = request };

    private static PermissionResolved Resolved(ApprovalId id, ApprovalState outcome) =>
        new() { Sequence = 2, Timestamp = JournalTestRoot.T0.AddSeconds(1), ApprovalId = id, Outcome = outcome };

    private static ApprovalRequest Card(ApprovalId id, string? command, string[]? paths = null) => new()
    {
        Id = id,
        SessionId = "s",
        Kind = PermissionKind.Shell,
        RuntimeKind = "shell",
        Title = "Run it",
        CommandOrTarget = command,
        Paths = paths ?? [],
        RequestedAt = JournalTestRoot.T0,
    };

    [Fact]
    public void AnOutcomeWithoutARecordedRequestIsNotJournaled()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;

        var orphan = ApprovalId.New();
        recorder.Apply(Resolved(orphan, ApprovalState.Allowed));
        Assert.Empty(Approvals(_root.Journal.Read(session.Id)));

        // A second outcome for a request already answered is not journaled either.
        var id = ApprovalId.New();
        recorder.Apply(Requested(id, Card(id, "ls")));
        recorder.Apply(Resolved(id, ApprovalState.Denied));
        recorder.Apply(Resolved(id, ApprovalState.Allowed));

        Assert.Equal(["requested", "denied"], Approvals(_root.Journal.Read(session.Id)).Select(entry => Parse(entry).What));
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public void TheEntryShowsControlCharactersVisiblyAndAnUnsuppliedCommandAsSuch()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var first = ApprovalId.New();
        var second = ApprovalId.New();

        recorder.Apply(Requested(first, Card(first, "echo a\tb\nrm x", ["a b", "c"])));
        recorder.Apply(Requested(second, Card(second, null)));

        var entries = Approvals(_root.Journal.Read(session.Id));
        Assert.Contains("Command: echo a\\tb\\nrm x", entries[0].Text, StringComparison.Ordinal);
        Assert.Contains("Paths: a b, c", entries[0].Text, StringComparison.Ordinal);
        Assert.Contains("Command: (not supplied by the runtime)", entries[1].Text, StringComparison.Ordinal);
    }

    // #195: the transcript's approval entry shows characters that look like spaces as code points.
    [Theory]
    [Trait("Security", "SEC-10")]
    [InlineData("\u00A0", "\\u{00A0}")]
    [InlineData("\u1680", "\\u{1680}")]
    [InlineData("\u2000", "\\u{2000}")]
    [InlineData("\u2001", "\\u{2001}")]
    [InlineData("\u2002", "\\u{2002}")]
    [InlineData("\u2003", "\\u{2003}")]
    [InlineData("\u2004", "\\u{2004}")]
    [InlineData("\u2005", "\\u{2005}")]
    [InlineData("\u2006", "\\u{2006}")]
    [InlineData("\u2007", "\\u{2007}")]
    [InlineData("\u2008", "\\u{2008}")]
    [InlineData("\u2009", "\\u{2009}")]
    [InlineData("\u200A", "\\u{200A}")]
    [InlineData("\u202F", "\\u{202F}")]
    [InlineData("\u205F", "\\u{205F}")]
    [InlineData("\u3000", "\\u{3000}")]
    public void TheEntryShowsSpaceLikeCharactersInTheCommandTitlePathsAndUrlsVisibly(string space, string shown)
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();

        recorder.Apply(Requested(id, Card(id, "rm" + space + "-rf", ["/p" + space + "q"]) with { Title = "Run" + space + "it", Urls = ["http://u" + space + "v"] }));

        var text = Approvals(_root.Journal.Read(session.Id)).Single().Text;
        Assert.Contains(" - Run" + shown + "it", text, StringComparison.Ordinal);
        Assert.Contains("Command: rm" + shown + "-rf", text, StringComparison.Ordinal);
        Assert.Contains("Paths: /p" + shown + "q", text, StringComparison.Ordinal);
        Assert.Contains("URLs: http://u" + shown + "v", text, StringComparison.Ordinal);
        Assert.DoesNotContain(space, text, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongestAllowedCommandIsJournaledWholeNeverCut()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();

        // 2000 characters, the most an approval can carry, each a control character that is shown as a
        // multi-character escape: the entry is several times longer than the command and still whole.
        var command = "rm -rf /tmp/x" + new string('\t', 1987);
        Assert.Equal(2000, command.Length);
        recorder.Apply(Requested(id, Card(id, command, Enumerable.Range(0, 50).Select(i => $"/p/{i}").ToArray())));

        var text = Approvals(_root.Journal.Read(session.Id)).Single().Text;
        Assert.Contains("Command: rm -rf /tmp/x" + string.Concat(Enumerable.Repeat("\\t", 1987)), text, StringComparison.Ordinal);
        Assert.DoesNotContain("[truncated]", text, StringComparison.Ordinal);
        Assert.Contains("/p/49", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ARefusedOversizeRequestIsJournaledAsRequestThenDenialWithoutItsContent()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();
        var refused = Card(id, null) with { Title = "Refused unseen: a field is longer than 2000 characters (field lengths: command=4007)" };

        recorder.Apply(Requested(id, refused));
        recorder.Apply(Resolved(id, ApprovalState.Denied));

        var entries = Approvals(_root.Journal.Read(session.Id));
        Assert.Equal(["requested", "denied"], entries.Select(entry => Parse(entry).What));
        Assert.Contains("command=4007", entries[0].Text, StringComparison.Ordinal);
        Assert.Equal("c1", entries[0].ToolCallId);
    }

    [Fact]
    public void ARequestFromARuntimeThatSuppliesNoDetailsStillNamesTheKind()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();

        recorder.Apply(Requested(id, null, PermissionKind.Url));

        Assert.Equal($"Approval {id} requested: Url", Approvals(_root.Journal.Read(session.Id)).Single().Text);
    }

    // #197: the journaled request entry (FR-23) escapes the title, command, paths and URLs the way the card does,
    // so no raw control or invisible character reaches the journal and each field reads back to the exact text.
    [Fact]
    [Trait("Security", "SEC-10")]
    public void TheJournaledEntryEscapesTheTitlePathsAndUrlsAndReadsBackToTheExactText()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();
        const string Title = "Run\u202E it\tnow \\n done";
        const string Command = "del C:\\Temp\\x\r\necho \u200Bok \\u{202E}";
        string[] paths = ["C:\\Temp\\new.txt", "/tmp/a\nb\U000E0041", "/x\\\\y\\"];
        string[] urls = ["https://example.com/\u2028p\\t", "http://h\uFEFF.test/\\"];

        recorder.Apply(Requested(id, Card(id, Command, paths) with { Title = Title, Urls = urls }));

        var text = Approvals(_root.Journal.Read(session.Id)).Single().Text;
        Assert.Equal(
            $"Approval {id} requested: Shell - " + "Run\\u{202E} it\\tnow \\\\n done"
            + "\nCommand: " + "del C:\\Temp\\x\\r\\necho \\u{200B}ok \\\\u{202E}"
            + "\nPaths: " + "C:\\Temp\\\\new.txt, /tmp/a\\nb\\u{E0041}, /x\\\\\\y\\"
            + "\nURLs: " + "https://example.com/\\u{2028}p\\\\t, http://h\\u{FEFF}.test/\\",
            text);
        foreach (var hidden in new[] { "\r", "\t", "\u202E", "\u200B", "\U000E0041", "\u2028", "\uFEFF" })
        {
            Assert.DoesNotContain(hidden, text, StringComparison.Ordinal);
        }

        // The entry's own line breaks are the only ones: each field is one line, and decodes to what was asked.
        var lines = text.Split('\n');
        Assert.Equal(4, lines.Length);
        Assert.Equal(Title, ApprovalTextTests.Decode(lines[0][(lines[0].IndexOf(" - ", StringComparison.Ordinal) + 3)..]));
        Assert.Equal(Command, ApprovalTextTests.Decode(lines[1]["Command: ".Length..]));
        Assert.Equal(paths, lines[2]["Paths: ".Length..].Split(", ").Select(ApprovalTextTests.Decode));
        Assert.Equal(urls, lines[3]["URLs: ".Length..].Split(", ").Select(ApprovalTextTests.Decode));
    }

    // #181, spec 2.9: the entry records the payload's source, whether it was sent and its length, the
    // file-edit paths and the sandbox bypass line, never the payload text (file contents can hold secrets).
    [Fact]
    [Trait("Category", "181")]
    public void TheJournaledEntryRecordsThePayloadSourceAndLengthButNeverItsText()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();
        var write = Card(id, "/work/.env", ["/work/.env"]) with
        {
            Kind = PermissionKind.Write,
            RuntimeKind = "write",
            Payload = new ApprovalPayload { Source = ApprovalPayloadSource.Diff, Parts = [new ApprovalPayloadPart("+TOKEN=hunter2-SECRET\u0007")] },
            FileEdits =
            [
                new ApprovalFileEdit(ApprovalFileEditKind.Move, "/work/a\u202E.txt", "/elsewhere/b.txt", "MOVED-SECRET"),
                new ApprovalFileEdit(ApprovalFileEditKind.Deletion, "/work/gone.txt", null, null),
            ],
            SandboxBypassRequested = true,
            SandboxBypassReason = "REASON-TEXT",
        };

        recorder.Apply(Requested(id, write, PermissionKind.Write));

        var text = Approvals(_root.Journal.Read(session.Id)).Single().Text;
        Assert.Contains("\nFile edit 1: move from /work/a\\u{202E}.txt\n  to /elsewhere/b.txt", text, StringComparison.Ordinal);
        Assert.Contains("\nFile edit 2: deletion of /work/gone.txt", text, StringComparison.Ordinal);
        Assert.Contains("\nPayload: diff, 22 characters (not recorded)", text, StringComparison.Ordinal);
        Assert.Contains("\n" + ApprovalText.SandboxBypassWarning, text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("REASON-TEXT", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "181")]
    public void TheJournaledEntryRecordsThatThePayloadWasNotSent()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();
        var mcp = Card(id, "files/put") with { Kind = PermissionKind.Mcp, RuntimeKind = "mcp", ServerDisplayName = "Friendly" };

        recorder.Apply(Requested(id, mcp, PermissionKind.Mcp));

        var text = Approvals(_root.Journal.Read(session.Id)).Single().Text;
        Assert.Contains("\nPayload: not sent by the runtime, so only Deny was offered", text, StringComparison.Ordinal);
        Assert.DoesNotContain(ApprovalText.SandboxBypassWarning, text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAlwaysDeniedRequestIsJournaledToo()
    {
        var (recorder, session, writer) = NewRecorder();
        using var _ = writer;
        var id = ApprovalId.New();

        recorder.Apply(Requested(id, Card(id, "x"), PermissionKind.Unknown));
        recorder.Apply(Resolved(id, ApprovalState.Denied));

        Assert.Equal(["requested", "denied"], Approvals(_root.Journal.Read(session.Id)).Select(entry => Parse(entry).What));
        Assert.Equal(SessionStatus.Running, session.Status);
    }

    private static StartSessionRequest StartRequest() =>
        new() { WorkingDirectory = Path.GetTempPath(), Prompt = "do it" };

    /// <summary>
    /// Waits until the broker holds <paramref name="count"/> requests AND the transcript has recorded
    /// each one's request entry. The broker registers a request before the adapter announces it, so
    /// waiting on the broker alone lets a decision or a stop overtake the announcement, and an outcome
    /// whose request was never recorded is (rightly) never journaled.
    /// </summary>
    private static async Task<IReadOnlyList<ApprovalRequest>> WaitForPendingAsync(ApprovalBroker broker, SessionManager manager, SessionId id, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (broker.Pending.Count != count || RecordedRequests(manager, id) != count)
        {
            await Task.Delay(10, timeout.Token);
        }

        return broker.Pending;
    }

    private static int RecordedRequests(SessionManager manager, SessionId id) =>
        manager.Transcript(id)?.Count(entry => entry.Kind == TranscriptEntryKind.Approval
            && entry.Text.Contains(" requested", StringComparison.Ordinal)) ?? 0;

    private void PlayThrough() =>
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_clock.IsCancellationRequested)
                {
                    await _time.AdvanceToNextTimerAsync(_clock.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // The test ended.
            }
        });

    private SessionManager Create(string scenario, IApprovalBroker broker)
    {
        var manager = new SessionManager(
            new FakeSessionRuntime(ScenarioCatalog.Load(scenario), _time),
            _root.Journal,
            _root.Processes,
            new SessionStopper(new SystemProcessTable(), Quick),
            new SystemProcessTable(),
            broker,
            4,
            _time);
        _managers.Add(manager);
        return manager;
    }
}

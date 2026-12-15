using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Workbench.Core.Journal;
using Workbench.Core.Sessions;
using Workbench.Core.Settings;

namespace Workbench.Tests.Journal;

/// <summary>
/// Writing and reading one session journal per session (WB-022, FR-23): a header that names the
/// format and version, then transcript entries and state changes, then an end record.
/// </summary>
public sealed class JsonlSessionJournalTests : IDisposable
{
    private readonly JournalTestRoot _root = new();

    public void Dispose() => _root.Dispose();

    [Fact]
    public void TheJournalIsOneJsonLinesFilePerSessionInTheJournalDirectory()
    {
        var id = SessionId.New();

        using (_root.Journal.Create(JournalTestRoot.Header(id)))
        {
        }

        Assert.Equal(Path.Combine(_root.Root, "data", "journal"), _root.Journal.Directory);
        Assert.Equal([id.Value.ToString("D") + ".jsonl"], _root.JournalFolderFiles());
    }

    [Fact]
    public void TheFirstLineIsAHeaderThatNamesTheFormatAndVersion()
    {
        var id = SessionId.New();

        using (_root.Journal.Create(JournalTestRoot.Header(id)))
        {
        }

        var firstLine = File.ReadAllLines(_root.Journal.PathOf(id))[0];
        using var header = JsonDocument.Parse(firstLine);
        Assert.Equal("header", header.RootElement.GetProperty("type").GetString());
        Assert.Equal("squad-workbench.journal", header.RootElement.GetProperty("format").GetString());
        Assert.Equal(1, header.RootElement.GetProperty("version").GetInt32());

        // A4: the session id is the GUID string, not an object such as {"Value": ...}.
        Assert.Equal(id.Value.ToString("D"), header.RootElement.GetProperty("sessionId").GetString());
    }

    [Fact]
    public void EntriesStateChangesAndTheEndReadBackAsWritten()
    {
        var id = SessionId.New();
        var header = JournalTestRoot.Header(id);
        TranscriptEntry[] entries =
        [
            new(0, JournalTestRoot.T0.AddSeconds(1), TranscriptEntryKind.User, "Fix the build"),
            new(1, JournalTestRoot.T0.AddSeconds(2), TranscriptEntryKind.MemberDispatch, "Parker takes it", "Parker", "call-1"),
            new(2, JournalTestRoot.T0.AddSeconds(3), TranscriptEntryKind.Assistant, "Line one\nline two \"quoted\" é ☃ \U0001F600 \\ \t"),
            new(3, JournalTestRoot.T0.AddSeconds(4), TranscriptEntryKind.ToolResult, string.Empty, toolCallId: "call-2"),
        ];
        SessionStatusChanged[] changes =
        [
            new(id, SessionStatus.Starting, SessionStatus.Running, JournalTestRoot.T0.AddSeconds(1), "started", null),
            new(id, SessionStatus.Running, SessionStatus.Completed, JournalTestRoot.T0.AddSeconds(5), null, ExitReason.Completed),
        ];
        var end = new JournalEnd(JournalTestRoot.T0.AddSeconds(5), SessionStatus.Completed, ExitReason.Completed);

        using (var writer = _root.Journal.Create(header))
        {
            writer.AppendState(changes[0]);
            foreach (var entry in entries)
            {
                writer.AppendEntry(entry);
            }

            writer.AppendState(changes[1]);
            writer.Complete(end);
        }

        var journal = _root.Journal.Read(id);

        Assert.Equal(header, journal.Header);
        Assert.Equal(entries, journal.Entries);
        Assert.Equal(changes, journal.StateChanges);
        Assert.Equal(end, journal.End);
        Assert.False(journal.TruncatedTail);
        Assert.Equal(SessionStatus.Completed, journal.LastStatus);
    }

    [Fact]
    public void TheHeaderOfASessionCarriesItsStartingFieldsButNotThePrompt()
    {
        var session = new Session(SessionId.New(), "/work/project", "a prompt", TimeProvider.System)
        {
            RepositoryRoot = "/work",
            ProjectKind = ProjectKind.Squad,
            RequestedAgent = "coordinator",
            Model = "model-x",
        };

        var header = JournalHeader.For(session);

        Assert.Equal(
            new JournalHeader(session.Id, session.CreatedAt, "/work/project", "/work", ProjectKind.Squad, "coordinator", "model-x"),
            header);
        using (_root.Journal.Create(header))
        {
        }

        Assert.DoesNotContain("a prompt", File.ReadAllText(_root.Journal.PathOf(session.Id)), StringComparison.Ordinal);
    }

    [Fact]
    public void TimesKeepTheirOffsetAndFullPrecision()
    {
        var id = SessionId.New();
        var time = new DateTimeOffset(2026, 12, 13, 10, 11, 12, TimeSpan.FromHours(-5)).AddTicks(1234567);

        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id) with { CreatedAt = time }))
        {
            writer.AppendEntry(new TranscriptEntry(0, time, TranscriptEntryKind.System, "x"));
        }

        var journal = _root.Journal.Read(id);
        Assert.Equal(time, journal.Header.CreatedAt);
        Assert.Equal(time.Offset, journal.Header.CreatedAt.Offset);
        Assert.Equal(time, journal.Entries[0].Time);
    }

    [Fact]
    public void AJournalThatWasNotCompletedReadsBackWithoutAnEnd()
    {
        var id = SessionId.New();

        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendState(new(id, SessionStatus.Starting, SessionStatus.Running, JournalTestRoot.T0, null, null));
        }

        var journal = _root.Journal.Read(id);
        Assert.Null(journal.End);
        Assert.Equal(SessionStatus.Running, journal.LastStatus);
    }

    [Fact]
    public void EachAppendIsOnDiskBeforeItReturns()
    {
        var id = SessionId.New();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));

        for (var sequence = 0; sequence < 5; sequence++)
        {
            writer.AppendEntry(new TranscriptEntry(sequence, JournalTestRoot.T0, TranscriptEntryKind.Assistant, $"entry {sequence}"));

            // Read through a separate handle while the writer is still open.
            var journal = _root.Journal.Read(id);
            Assert.Equal(sequence + 1, journal.Entries.Count);
            Assert.False(journal.TruncatedTail);
        }
    }

    [Fact]
    public void ASessionCannotGetASecondJournal()
    {
        var id = SessionId.New();
        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.User, "keep me"));
        }

        Assert.Throws<IOException>(() => _root.Journal.Create(JournalTestRoot.Header(id)));

        Assert.Equal("keep me", Assert.Single(_root.Journal.Read(id).Entries).Text);
        Assert.Equal([id.Value.ToString("D") + ".jsonl"], _root.JournalFolderFiles());
    }

    [Fact]
    public void AStateChangeOfAnotherSessionIsRefused()
    {
        var id = SessionId.New();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));

        Assert.Throws<ArgumentException>(() => writer.AppendState(
            new(SessionId.New(), SessionStatus.Starting, SessionStatus.Running, JournalTestRoot.T0, null, null)));
    }

    [Theory]
    [InlineData(SessionStatus.Running, ExitReason.Completed)]
    [InlineData(SessionStatus.Stopped, ExitReason.Completed)]
    [InlineData(SessionStatus.Failed, ExitReason.StoppedByUser)]
    public void AnEndWhoseExitReasonDoesNotFitItsStateIsRefused(SessionStatus status, ExitReason exitReason)
    {
        var id = SessionId.New();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));

        Assert.Throws<ArgumentException>(() => writer.Complete(new JournalEnd(JournalTestRoot.T0, status, exitReason)));

        writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.System, "still open"));
    }

    [Fact]
    public void NothingCanBeAppendedAfterTheEnd()
    {
        var id = SessionId.New();
        using var writer = _root.Journal.Create(JournalTestRoot.Header(id));
        writer.Complete(new JournalEnd(JournalTestRoot.T0, SessionStatus.Stopped, ExitReason.StoppedByUser));

        Assert.Throws<ObjectDisposedException>(() =>
            writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.System, "late")));
        Assert.Throws<ObjectDisposedException>(() =>
            writer.Complete(new JournalEnd(JournalTestRoot.T0, SessionStatus.Stopped, ExitReason.StoppedByUser)));
        Assert.Empty(_root.Journal.Read(id).Entries);
    }

    [Fact]
    public async Task ConcurrentAppendsNeverInterleaveTheirLines()
    {
        var id = SessionId.New();
        const int Writers = 8;
        const int PerWriter = 200;
        var text = new string('y', 3000);

        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            await Task.WhenAll(Enumerable.Range(0, Writers).Select(w => Task.Run(() =>
            {
                for (var i = 0; i < PerWriter; i++)
                {
                    writer.AppendEntry(new TranscriptEntry((w * PerWriter) + i, JournalTestRoot.T0, TranscriptEntryKind.Assistant, text));
                }
            })));
        }

        var journal = _root.Journal.Read(id);
        Assert.Equal(Writers * PerWriter, journal.Entries.Count);
        Assert.Equal(Enumerable.Range(0, Writers * PerWriter).Select(i => (long)i), journal.Entries.Select(e => e.Sequence).Order());
        Assert.All(journal.Entries, entry => Assert.Equal(text, entry.Text));
    }

    [Fact]
    public void ListSessionsFindsJournalsAndIgnoresEverythingElse()
    {
        var first = SessionId.New();
        var second = SessionId.New();
        using (_root.Journal.Create(JournalTestRoot.Header(first)))
        using (_root.Journal.Create(JournalTestRoot.Header(second)))
        {
        }

        _root.Processes.Write(first, []);
        var folder = _root.Directories.Journal;
        File.WriteAllText(Path.Combine(folder, "notes.jsonl"), "x");
        File.WriteAllText(Path.Combine(folder, Guid.Empty.ToString("D") + ".jsonl"), "x");
        File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("D").ToUpperInvariant() + ".jsonl"), "x");
        File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("N") + ".jsonl"), "x");
        File.WriteAllText(Path.Combine(folder, Guid.NewGuid().ToString("D") + ".jsonl.tmp-0123"), "x");

        Assert.Equal(
            new[] { first, second }.OrderBy(id => id.Value),
            _root.Journal.ListSessions().OrderBy(id => id.Value));
    }

    [Fact]
    public void ListSessionsIsEmptyBeforeAnyJournalExists()
    {
        Assert.Empty(_root.Journal.ListSessions());
        Assert.False(Directory.Exists(_root.Directories.Journal));
    }

    [Fact]
    public void JournalFilesAreReadableOnlyByTheUser()
    {
        var id = SessionId.New();
        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendEntry(new TranscriptEntry(0, JournalTestRoot.T0, TranscriptEntryKind.User, "private"));
        }

        _root.AssertOwnerOnly(_root.Journal.PathOf(id));
    }

    [Fact]
    public void CreatingAJournalLeavesNoTemporaryFile()
    {
        var id = SessionId.New();
        using (_root.Journal.Create(JournalTestRoot.Header(id)))
        {
        }

        Assert.DoesNotContain(_root.JournalFolderFiles(), name => name.Contains(".tmp-", StringComparison.Ordinal));
    }

    /// <summary>
    /// Enum values are written by name, so the journal never depends on enum numbering (WB-019
    /// review: ExitReason numbering must stay stable). This pins every name the format uses: a
    /// rename fails here before it can make old journals unreadable.
    /// </summary>
    [Fact]
    public void EnumValuesAreWrittenByTheirPinnedNames()
    {
        Assert.Equal(
            ["Completed", "StoppedByUser", "StoppedBeforeStart", "StartFailed", "RuntimeFailed"],
            Enum.GetValues<ExitReason>().Select(value => value.ToString()));
        Assert.Equal(
            ["Starting", "Running", "AwaitingApproval", "AwaitingInput", "Stopping", "Stopped", "Completed", "Failed"],
            Enum.GetValues<SessionStatus>().Select(value => value.ToString()));
        Assert.Equal(
            ["User", "Assistant", "ToolCall", "ToolResult", "System", "MemberDispatch", "Approval"],
            Enum.GetValues<TranscriptEntryKind>().Select(value => value.ToString()));
        Assert.Equal(["Plain", "Squad"], Enum.GetValues<ProjectKind>().Select(value => value.ToString()));

        var id = SessionId.New();
        using (var writer = _root.Journal.Create(JournalTestRoot.Header(id)))
        {
            writer.AppendState(new(id, SessionStatus.Starting, SessionStatus.Failed, JournalTestRoot.T0, null, ExitReason.StoppedBeforeStart));
            writer.Complete(new JournalEnd(JournalTestRoot.T0, SessionStatus.Failed, ExitReason.StoppedBeforeStart));
        }

        var lines = File.ReadAllLines(_root.Journal.PathOf(id), Encoding.UTF8);
        Assert.Contains("\"projectKind\":\"Squad\"", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"from\":\"Starting\",\"to\":\"Failed\"", lines[1], StringComparison.Ordinal);
        Assert.Contains("\"exitReason\":\"StoppedBeforeStart\"", lines[1], StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Failed\",\"exitReason\":\"StoppedBeforeStart\"", lines[2], StringComparison.Ordinal);
    }

    [Fact]
    public void TheJournalAndProcessStoreAreRegisteredOverTheUserDirectories()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IUserDirectories>(_root.Directories);
        services.AddWorkbenchJournal();
        using var provider = services.BuildServiceProvider();

        var journal = provider.GetRequiredService<IJournal>();
        Assert.Same(journal, provider.GetRequiredService<IJournal>());
        Assert.Equal(_root.Directories.Journal, journal.Directory);
        Assert.IsType<ProcessRecordStore>(provider.GetRequiredService<IProcessRecordStore>());
    }
}

using GitHub.Copilot;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core.Journal;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

namespace Workbench.Copilot.Tests;

/// <summary>
/// WB-058 against the recorded Spike B stream (<c>dispatch-two.events.jsonl</c>): the real translator
/// and the real transcript recorder light up Ash and then Dallas when each dispatch starts, drop each
/// when its own dispatch ends, and mark each member's entries with that member.
/// </summary>
[Trait("Category", "WB-058")]
public sealed class MemberActivityFixtureTests
{
    private static readonly DateTimeOffset AshStarted = DateTimeOffset.Parse("2026-12-13T04:38:08.7550000+00:00", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly DateTimeOffset DallasStarted = DateTimeOffset.Parse("2026-12-13T04:38:08.7560000+00:00", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly DateTimeOffset AshFinished = DateTimeOffset.Parse("2026-12-13T04:38:15.3680000+00:00", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly DateTimeOffset DallasFinished = DateTimeOffset.Parse("2026-12-13T04:38:16.0990000+00:00", System.Globalization.CultureInfo.InvariantCulture);

    private sealed class NullJournal(SessionId id) : ISessionJournalWriter
    {
        public SessionId SessionId { get; } = id;

        public string Path => "/dev/null";

        public void AppendEntry(TranscriptEntry entry)
        {
        }

        public void AppendState(SessionStatusChanged change)
        {
        }

        public void Complete(JournalEnd end)
        {
        }

        public void Dispose()
        {
        }
    }

    private static readonly DateTimeOffset AshTaskFinished = DateTimeOffset.Parse("2026-12-13T04:38:15.3700000+00:00", System.Globalization.CultureInfo.InvariantCulture);
    private static readonly DateTimeOffset DallasTaskFinished = DateTimeOffset.Parse("2026-12-13T04:38:16.1000000+00:00", System.Globalization.CultureInfo.InvariantCulture);

    private static List<TranscriptEntry> Record(Func<SessionEvent, bool>? keep = null)
    {
        var session = new Session(SessionId.New(), "/work/project", "Dispatch Ash and Dallas", TimeProvider.System);
        session.TransitionTo(SessionStatus.Running);
        var recorder = new TranscriptRecorder(session, new NullJournal(session.Id));
        var translator = new CopilotEventTranslator(NullLogger.Instance);
        var entries = new List<TranscriptEntry>();
        long sequence = 0;
        foreach (var sdkEvent in TranslatorTests.RecordedEvents().Where(keep ?? (_ => true)))
        {
            if (translator.Translate(sdkEvent) is { } runtimeEvent)
            {
                entries.AddRange(recorder.Apply(runtimeEvent with { Sequence = ++sequence }));
            }
        }

        return entries;
    }

    private static List<(DateTimeOffset At, string Working)> Timeline(List<TranscriptEntry> entries, out ActiveMembers active)
    {
        active = new ActiveMembers();
        var timeline = new List<(DateTimeOffset At, string Working)>();
        foreach (var entry in entries)
        {
            if (active.Apply(entry))
            {
                timeline.Add((entry.Time, string.Join(",", active.Working.Select(member => member.MemberName))));
            }
        }

        return timeline;
    }

    [Fact]
    public void TheRightMembersLightUpAtTheRightTimes()
    {
        var timeline = Timeline(Record(), out var active);

        Assert.Equal(
            [(AshStarted, "ash"), (DallasStarted, "ash,dallas"), (AshFinished, "dallas"), (DallasFinished, "")],
            timeline);
        Assert.False(active.Overflowed);
    }

    [Fact]
    public void WithoutTheDispatchEndsTheTaskCallsResultsStillClearEachMember()
    {
        var timeline = Timeline(Record(sdkEvent => sdkEvent is not SubagentCompletedEvent), out var active);

        Assert.Equal(
            [(AshStarted, "ash"), (DallasStarted, "ash,dallas"), (AshTaskFinished, "dallas"), (DallasTaskFinished, "")],
            timeline);
        Assert.Empty(active.Working);
    }

    [Fact]
    public void EachWorkingMemberCarriesWhatItWasAskedToDo()
    {
        var active = new ActiveMembers();
        var seen = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var entry in Record())
        {
            active.Apply(entry);
            foreach (var member in active.Working)
            {
                seen[member.MemberName!] = member.Task;
            }
        }

        Assert.Equal("🔧 Ash: Run one shell command", seen["ash"]);
        Assert.Equal("🧪 Dallas: Run one shell command", seen["dallas"]);
    }

    [Fact]
    public void EachMembersEntriesAreMarkedWithThatMemberAndTheCoordinatorsAreNot()
    {
        var entries = Record();

        var shell = entries.Where(entry => entry.Kind == TranscriptEntryKind.ToolCall && entry.Text.StartsWith("bash", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, shell.Count);
        Assert.Equal(["ash", "dallas"], shell.Select(entry => entry.MemberName).Order(StringComparer.Ordinal));

        var dispatches = entries.Where(entry => entry.Kind == TranscriptEntryKind.ToolCall && entry.Text.StartsWith("task", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, dispatches.Count);
        Assert.All(dispatches, entry => Assert.Null(entry.MemberName));

        var replies = entries.Where(entry => entry is { Kind: TranscriptEntryKind.Assistant, Text: "DONE" }).ToList();
        Assert.Contains(replies, entry => entry.MemberName == "ash");
        Assert.Contains(entries, entry => entry is { Kind: TranscriptEntryKind.Assistant, MemberName: null } && entry.Text.Contains("Dispatching", StringComparison.Ordinal));
    }
}

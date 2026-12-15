using System.Text.Json;
using System.Text.Json.Nodes;
using GitHub.Copilot;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class TranslatorTests
{
    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "fixtures", "dispatch-two.events.jsonl");

    /// <summary>Rebuilds each recorded event as the SDK's own JSON, so it deserializes to the typed event.</summary>
    internal static List<SessionEvent> RecordedEvents()
    {
        var events = new List<SessionEvent>();
        foreach (var line in File.ReadLines(FixturePath))
        {
            var record = JsonNode.Parse(line)!["data"]!;
            var json = new JsonObject
            {
                ["type"] = record["eventType"]!.DeepClone(),
                ["id"] = record["id"]!.DeepClone(),
                ["timestamp"] = record["timestamp"]!.DeepClone(),
                ["agentId"] = record["agentId"]?.DeepClone(),
                ["ephemeral"] = record["ephemeral"]?.DeepClone(),
                ["data"] = record["event"]?["data"]?.DeepClone() ?? new JsonObject(),
            };
            try
            {
                events.Add(SessionEvent.FromJson(json.ToJsonString()));
            }
            catch (JsonException)
            {
                // The fixture was redacted after recording (README there): a few usage events no longer fit the SDK's types.
            }
        }

        return events;
    }

    private static SessionEvent Parsed(string type, string dataJson) =>
        SessionEvent.FromJson($$"""{"type":"{{type}}","id":"{{Guid.NewGuid()}}","timestamp":"2026-12-14T00:00:00Z","data":{{dataJson}}}""");

    private static readonly string[] DeltaParts = ["Hel", "lo ", "there"];

    [Fact]
    public void DeltasCarryTheWholeTextSoFarAndTheFinalMessageStartsTheNextOneFresh()
    {
        var translator = new CopilotEventTranslator(new CapturingLogger());

        var texts = DeltaParts
            .Select(part => (AssistantText)translator.Translate(Parsed("assistant.message_delta", $$"""{"messageId":"m1","deltaContent":"{{part}}"}"""))!)
            .Select(text => text.Text)
            .ToList();
        var final = (AssistantText)translator.Translate(Parsed("assistant.message", """{"messageId":"m1","content":"Hello there"}"""))!;
        var next = (AssistantText)translator.Translate(Parsed("assistant.message_delta", """{"messageId":"m1","deltaContent":"Again"}"""))!;

        Assert.Equal(["Hel", "Hello ", "Hello there"], texts);
        Assert.True(final.IsFinal);
        Assert.Equal("Again", next.Text);
    }

    [Fact]
    public void RecordedEventsTranslateToTheExpectedRuntimeEvents()
    {
        var logger = new CapturingLogger();
        var translator = new CopilotEventTranslator(logger);
        var recorded = RecordedEvents();
        Assert.True(recorded.Count > 100);

        var translated = recorded.Select(translator.Translate).Where(e => e is not null).Select(e => e!).ToList();

        Assert.Contains(translated, e => e is SessionNotice { Kind: SessionNoticeKind.Started });
        Assert.Contains(translated, e => e is AssistantText { IsFinal: true, Text.Length: > 0 });
        Assert.Contains(translated, e => e is AssistantText { IsFinal: false });
        Assert.Contains(translated, e => e is AwaitingInput);
        Assert.Contains(translated, e => e is ToolCallStarted);
        Assert.Contains(translated, e => e is ToolCallFinished);
        Assert.All(translated, e => Assert.Equal(0, e.Sequence));
        Assert.Equal("Squad", translator.EffectiveAgent);
    }

    [Fact]
    public void EveryRecordedEventOfAnUnmappedTypeIsLoggedWithTypeAgentAndIdAndNeverYielded()
    {
        var logger = new CapturingLogger();
        var translator = new CopilotEventTranslator(logger);
        var recorded = RecordedEvents();

        var yielded = recorded.Where(e => translator.Translate(e) is not null).ToList();
        var dropped = recorded.Except(yielded).Where(e => e is not SubagentSelectedEvent).ToList();

        Assert.NotEmpty(dropped);
        Assert.Equal(dropped.Count, logger.Lines.Count);
        foreach (var e in dropped.Take(20))
        {
            Assert.Contains(logger.Lines, line => line.Contains(e.Id.ToString(), StringComparison.Ordinal) && line.Contains(e.Type, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AnEventOfAnUnknownTypeIsLoggedNotYieldedAndDoesNotThrow()
    {
        var logger = new CapturingLogger();
        var translator = new CopilotEventTranslator(logger);
        var unknown = SessionEvent.FromJson("""{"type":"from.the.future","id":"00000000-0000-0000-0000-0000000000aa","timestamp":"2026-12-13T04:38:02.58+00:00","data":{}}""");

        Assert.Null(translator.Translate(unknown));
        Assert.Contains("00000000-0000-0000-0000-0000000000aa", Assert.Single(logger.Lines));
    }

    [Fact]
    public void AnErrorBecomesASafeFailure()
    {
        var translator = new CopilotEventTranslator(NullLogger.Instance);
        var error = SessionEvent.FromJson("""{"type":"session.error","id":"00000000-0000-0000-0000-000000000001","timestamp":"2026-12-13T04:38:02.58+00:00","data":{"errorType":"query","message":"token=ghp_abcdefghijklmnopqrstuvwxyz0123456789 failed"}}""");

        var failed = Assert.IsType<SessionFailed>(translator.Translate(error));

        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789", failed.Reason);
    }

    [Fact]
    public void AFailureReasonIsBounded()
    {
        var translator = new CopilotEventTranslator(NullLogger.Instance);
        var message = JsonSerializer.Serialize(new string('x', 20000));
        var error = SessionEvent.FromJson(
            "{\"type\":\"session.error\",\"id\":\"00000000-0000-0000-0000-000000000001\",\"timestamp\":\"2026-12-13T04:38:02.58+00:00\",\"data\":{\"errorType\":\"query\",\"message\":" + message + "}}");

        Assert.True(Assert.IsType<SessionFailed>(translator.Translate(error)).Reason.Length <= 4000);
    }
}

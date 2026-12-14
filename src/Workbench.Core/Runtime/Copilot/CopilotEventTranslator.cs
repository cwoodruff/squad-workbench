using GitHub.Copilot;
using Microsoft.Extensions.Logging;
using Workbench.Core.Diagnostics;

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// Turns SDK session events into <see cref="RuntimeEvent"/>s (ADR-0004 "EventStream"). It maps
/// the events the adapter understands today and logs every other one (type, <c>agentId</c>, <c>id</c>)
/// without yielding it: an unknown event never fails the session and never becomes an entry.
/// WB-025 completes the mapping.
/// </summary>
/// <remarks>
/// The result has no sequence number yet: the session runtime assigns it when the event
/// is published, so the sequence is strictly increasing in the order events are yielded.
/// </remarks>
internal sealed class CopilotEventTranslator
{
    private const int MaxTextLength = 4000;

    private const int MaxPartialMessages = 64;

    private const int MaxRawPartialLength = 16_000;

    private readonly ILogger _logger;

    private readonly Lock _partialLock = new();

    private readonly Dictionary<string, string> _partial = new(StringComparer.Ordinal);

    public CopilotEventTranslator(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        _logger = logger;
    }

    /// <summary>The effective agent reported by the runtime (<c>subagent.selected</c> of the root), or null so far.</summary>
    public string? EffectiveAgent { get; private set; }

    // AssistantText carries the whole text so far (RuntimeEvent contract); the SDK's delta carries only the new part.
    private string AccumulateDelta(string messageId, string? delta)
    {
        lock (_partialLock)
        {
            if (!_partial.TryGetValue(messageId, out var soFar))
            {
                if (_partial.Count >= MaxPartialMessages)
                {
                    _partial.Clear();
                }

                soFar = string.Empty;
            }

            // Raw text is kept (a secret split across two deltas is only recognisable whole) but bounded.
            var raw = soFar.Length >= MaxRawPartialLength ? soFar : soFar + delta;
            _partial[messageId] = raw;
            return Safe(raw);
        }
    }

    private void ForgetPartial(string messageId)
    {
        lock (_partialLock)
        {
            _partial.Remove(messageId);
        }
    }

    public RuntimeEvent? Translate(SessionEvent sdkEvent)
    {
        ArgumentNullException.ThrowIfNull(sdkEvent);

        var member = sdkEvent.AgentId is { Length: > 0 } agentId ? new RuntimeMember(agentId, null) : null;
        var timestamp = sdkEvent.Timestamp;

        switch (sdkEvent)
        {
            case SessionStartEvent:
                return new SessionNotice { Sequence = 0, Timestamp = timestamp, Member = member, Kind = SessionNoticeKind.Started };

            case SubagentSelectedEvent selected when sdkEvent.AgentId is null:
                EffectiveAgent = selected.Data.AgentName;
                return null;

            case AssistantMessageEvent { Data.Content.Length: > 0 } message:
                ForgetPartial(message.Data.MessageId);
                return new AssistantText
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    MessageId = message.Data.MessageId,
                    Text = message.Data.Content,
                    IsFinal = true,
                };

            case AssistantMessageDeltaEvent delta:
                return new AssistantText
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    MessageId = delta.Data.MessageId,
                    Text = AccumulateDelta(delta.Data.MessageId, delta.Data.DeltaContent),
                    IsFinal = false,
                };

            case SessionIdleEvent when member is null:
                return new AwaitingInput { Sequence = 0, Timestamp = timestamp };

            case SessionShutdownEvent shutdown:
                return shutdown.Data.ShutdownType == ShutdownType.Error
                    ? new SessionFailed { Sequence = 0, Timestamp = timestamp, Member = member, Reason = Safe(shutdown.Data.ErrorReason ?? "the runtime shut the session down with an error") }
                    : new SessionCompleted { Sequence = 0, Timestamp = timestamp, Member = member };

            case SessionErrorEvent error:
                return new SessionFailed { Sequence = 0, Timestamp = timestamp, Member = member, Reason = Safe(error.Data.ErrorType + ": " + error.Data.Message) };

            case ToolExecutionStartEvent tool:
                return new ToolCallStarted
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    ToolCallId = tool.Data.ToolCallId,
                    ToolName = tool.Data.ToolName,
                    Arguments = tool.Data.Arguments is { } arguments ? Safe(arguments.GetRawText()) : null,
                };

            case ToolExecutionCompleteEvent done:
                return new ToolCallFinished { Sequence = 0, Timestamp = timestamp, Member = member, ToolCallId = done.Data.ToolCallId, Succeeded = done.Data.Success };

            case SubagentStartedEvent started:
                return new MemberDispatchStarted
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    ToolCallId = started.Data.ToolCallId,
                    Dispatched = new RuntimeMember(started.Data.AgentName, started.Data.AgentDisplayName),
                    Description = Safe(started.Data.AgentDescription),
                };

            case SubagentCompletedEvent finished:
                return new MemberDispatchFinished
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    ToolCallId = finished.Data.ToolCallId,
                    Dispatched = new RuntimeMember(finished.Data.AgentName, finished.Data.AgentDisplayName),
                    Outcome = MemberDispatchOutcome.Finished,
                };

            case SubagentFailedEvent failed:
                return new MemberDispatchFinished
                {
                    Sequence = 0,
                    Timestamp = timestamp,
                    Member = member,
                    ToolCallId = failed.Data.ToolCallId,
                    Dispatched = new RuntimeMember(failed.Data.AgentName, failed.Data.AgentDisplayName),
                    Outcome = MemberDispatchOutcome.Failed,
                    Error = Safe(failed.Data.Error),
                };

            case SessionWarningEvent warning:
                return Notice(warning, SessionNoticeKind.Warning, warning.Data.Message, member);

            case SessionInfoEvent info:
                return Notice(info, SessionNoticeKind.Info, info.Data.Message, member);

            case AbortEvent:
                return new SessionNotice { Sequence = 0, Timestamp = timestamp, Member = member, Kind = SessionNoticeKind.Aborted };

            default:
                LogUnmapped(sdkEvent.Type, sdkEvent.AgentId, sdkEvent.Id);
                return null;
        }
    }

    private static SessionNotice Notice(SessionEvent source, SessionNoticeKind kind, string text, RuntimeMember? member) =>
        new() { Sequence = 0, Timestamp = source.Timestamp, Member = member, Kind = kind, Detail = Safe(text) };

    /// <summary>Runtime text is untrusted: redact secrets and bound the length.</summary>
    private static string Safe(string text)
    {
        var redacted = SecretRedactor.RedactText(text);
        return redacted.Length > MaxTextLength ? redacted[..MaxTextLength] : redacted;
    }

    // LoggerMessage.Define rather than the generator: Core's compile-set guard (see SettingsStore).
    private static readonly Action<ILogger, string, string?, Guid, Exception?> Unmapped =
        LoggerMessage.Define<string, string?, Guid>(
            LogLevel.Debug,
            new EventId(2401, nameof(Unmapped)),
            "Unmapped Copilot session event: type {EventType}, agentId {AgentId}, id {EventId}");

    private void LogUnmapped(string eventType, string? agentId, Guid eventId) => Unmapped(_logger, eventType, agentId, eventId, null);
}

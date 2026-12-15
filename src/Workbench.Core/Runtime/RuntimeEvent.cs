using Workbench.Core.Approvals;

namespace Workbench.Core.Runtime;

/// <summary>
/// Something that happened in a runtime session, as yielded by
/// <see cref="IRuntimeSession.Events"/>. The hierarchy is closed: adapters use only the types in
/// this file, and every type maps to a transcript entry kind or a session state change of spec
/// 2.9 (see <see cref="RuntimeEventMap"/>), with no exemption. A runtime event the adapter cannot
/// map is not represented here at all: the adapter logs it and never yields it (see
/// <see cref="IRuntimeSession"/>).
/// </summary>
/// <remarks>
/// Ordering and termination rules are on <see cref="IRuntimeSession"/>. Every string an event
/// carries comes from the runtime or the model and is untrusted (SEC-10, SEC-11).
/// </remarks>
public abstract record RuntimeEvent
{
    /// <summary>Position in the session's event sequence: 1 for the first event, then +1, no gaps.</summary>
    public required long Sequence { get; init; }

    /// <summary>When the adapter received the event from the runtime.</summary>
    public required DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// The team member whose dispatch produced the event, or null. Read it together with
    /// <see cref="RuntimeCapabilities.MemberAttribution"/>: with attribution, null means the
    /// coordinator; with <see cref="MemberAttribution.None"/>, null means "unattributed".
    /// </summary>
    public RuntimeMember? Member { get; init; }
}

/// <summary>
/// A team member dispatch as the runtime identifies it.
/// </summary>
/// <param name="AgentId">
/// The runtime's identifier for the dispatch. Reliable: every event of the dispatch carries the
/// same value (ADR-0004, <c>MemberAttribution</c>).
/// </param>
/// <param name="Name">
/// The member name, or null when the runtime has not supplied one yet. On the Copilot SDK route
/// the model supplies it, so it is untrusted text: match it to the roster case-insensitively and
/// show it as an unrecognized member when it matches nobody.
/// </param>
public sealed record RuntimeMember(string AgentId, string? Name);

/// <summary>
/// Assistant text. Live text arrives as several non-final events with the same
/// <see cref="MessageId"/>, each carrying the whole text so far; the final event replaces them.
/// </summary>
public sealed record AssistantText : RuntimeEvent
{
    /// <summary>Groups the partial and final events of one message.</summary>
    public required string MessageId { get; init; }

    /// <summary>The whole text of the message so far.</summary>
    public required string Text { get; init; }

    /// <summary>True for the final text of the message. Exactly one final event per message.</summary>
    public required bool IsFinal { get; init; }
}

/// <summary>A tool call started. Not used for member dispatches, see <see cref="MemberDispatchStarted"/>.</summary>
public sealed record ToolCallStarted : RuntimeEvent
{
    /// <summary>The runtime's tool call id. It may repeat across permission requests.</summary>
    public required string ToolCallId { get; init; }

    /// <summary>The tool's name as the runtime reports it.</summary>
    public required string ToolName { get; init; }

    /// <summary>The arguments as text (for a shell tool, the command), or null.</summary>
    public string? Arguments { get; init; }
}

/// <summary>A tool call finished. Follows the <see cref="ToolCallStarted"/> with the same id.</summary>
public sealed record ToolCallFinished : RuntimeEvent
{
    /// <summary>The runtime's tool call id.</summary>
    public required string ToolCallId { get; init; }

    /// <summary>Whether the runtime reports the call as successful.</summary>
    public required bool Succeeded { get; init; }

    /// <summary>The result text, or the error text when <see cref="Succeeded"/> is false.</summary>
    public string? Result { get; init; }
}

/// <summary>
/// The runtime asked for permission. The adapter yields it after
/// <see cref="IApprovalBroker.RequestAsync"/> has returned its task (so the request, with the
/// literal command, is already in <see cref="IApprovalBroker.Pending"/>) and before it awaits
/// that task. A request whose kind <see cref="PermissionKinds.IsAlwaysDenied"/> is yielded the
/// same way but is never in <see cref="IApprovalBroker.Pending"/>; it makes a system entry only
/// and does not change the session state.
/// </summary>
public sealed record PermissionRequested : RuntimeEvent
{
    /// <summary>The id the adapter minted for this invocation of the permission handler.</summary>
    public required ApprovalId ApprovalId { get; init; }

    /// <summary>The tool call the request belongs to, for correlation and attribution only.</summary>
    public string? ToolCallId { get; init; }

    /// <summary>The kind of permission asked for.</summary>
    public required PermissionKind Kind { get; init; }

    /// <summary>
    /// The request as the card shows it: literal command, paths and URLs. The transcript and the
    /// journal record it (WB-044). Null from a runtime that does not supply it; the entry then
    /// names only the kind.
    /// </summary>
    public Approvals.ApprovalRequest? Request { get; init; }
}

/// <summary>
/// A permission request left the pending state. Yielded after the broker's task completed and
/// before the decision is returned to the runtime. Its <see cref="Outcome"/> is the
/// <see cref="ApprovalResolution.State"/> the broker returned, or Cancelled when the session
/// ended, or Denied when the broker's result was not a valid resolution. Every <see cref="PermissionRequested"/> has
/// exactly one, and it always comes before the terminal event and before the sequence ends after
/// a stop. The end of a session resolves a pending request only as
/// <see cref="ApprovalState.Cancelled"/>; <see cref="ApprovalState.Expired"/> comes only from the
/// optional deny-after timeout.
/// </summary>
/// <remarks>
/// It moves the session back to <see cref="Sessions.SessionStatus.Running"/> only from
/// <see cref="Sessions.SessionStatus.AwaitingApproval"/> and only when no other approval of the
/// session is pending. A <see cref="ApprovalState.Cancelled"/> outcome changes no state: the
/// session is already stopping or failing.
/// </remarks>
public sealed record PermissionResolved : RuntimeEvent
{
    /// <summary>The request's id.</summary>
    public required ApprovalId ApprovalId { get; init; }

    /// <summary>How it ended. Never <see cref="ApprovalState.Pending"/>.</summary>
    public required ApprovalState Outcome { get; init; }
}

/// <summary>The runtime finished its turn and waits for user input.</summary>
public sealed record AwaitingInput : RuntimeEvent;

/// <summary>
/// The coordinator dispatched a team member. <see cref="RuntimeEvent.Member"/> is the
/// dispatcher (null for the coordinator); <see cref="Dispatched"/> is the member dispatched.
/// </summary>
public sealed record MemberDispatchStarted : RuntimeEvent
{
    /// <summary>The tool call id of the dispatch.</summary>
    public required string ToolCallId { get; init; }

    /// <summary>The dispatched member. Its name may be model-supplied, see <see cref="RuntimeMember"/>.</summary>
    public required RuntimeMember Dispatched { get; init; }

    /// <summary>What the member was asked to do, or null.</summary>
    public string? Description { get; init; }
}

/// <summary>
/// A dispatched member stopped working. Follows its <see cref="MemberDispatchStarted"/>.
/// </summary>
public sealed record MemberDispatchFinished : RuntimeEvent
{
    /// <summary>The tool call id of the dispatch.</summary>
    public required string ToolCallId { get; init; }

    /// <summary>The dispatched member.</summary>
    public required RuntimeMember Dispatched { get; init; }

    /// <summary>Whether the member finished or failed. Never read as "the work succeeded".</summary>
    public required MemberDispatchOutcome Outcome { get; init; }

    /// <summary>The error text when <see cref="Outcome"/> is <see cref="MemberDispatchOutcome.Failed"/>.</summary>
    public string? Error { get; init; }
}

/// <summary>How a member dispatch ended.</summary>
public enum MemberDispatchOutcome
{
    /// <summary>
    /// The member finished. This says nothing about whether its work succeeded: on the Copilot
    /// SDK route it is reported for a member whose command was denied (ADR-0004).
    /// </summary>
    Finished = 0,

    /// <summary>The runtime reports that the member failed.</summary>
    Failed = 1,
}

/// <summary>A session-level notice shown as a short system line.</summary>
public sealed record SessionNotice : RuntimeEvent
{
    /// <summary>Which notice. The UI shows a fixed phrase per kind.</summary>
    public required SessionNoticeKind Kind { get; init; }

    /// <summary>Extra text from the runtime, or null.</summary>
    public string? Detail { get; init; }
}

/// <summary>Kinds of <see cref="SessionNotice"/>.</summary>
public enum SessionNoticeKind
{
    /// <summary>The runtime started the session.</summary>
    Started = 0,

    /// <summary>The runtime reported a warning.</summary>
    Warning = 1,

    /// <summary>The runtime reported information.</summary>
    Info = 2,

    /// <summary>The runtime reported a non-fatal error.</summary>
    Error = 3,

    /// <summary>The model changed.</summary>
    ModelChanged = 4,

    /// <summary>The current turn was aborted.</summary>
    Aborted = 5,
}

/// <summary>The session completed on its own. Terminal: always the last event.</summary>
public sealed record SessionCompleted : RuntimeEvent;

/// <summary>The session failed. Terminal: always the last event.</summary>
public sealed record SessionFailed : RuntimeEvent
{
    /// <summary>Why, safe to show (no secrets).</summary>
    public required string Reason { get; init; }
}

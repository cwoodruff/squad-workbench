using Workbench.Core.Approvals;
using Workbench.Core.Sessions;

namespace Workbench.Core.Runtime;

/// <summary>
/// What each <see cref="RuntimeEvent"/> does to a session in spec 2.9 terms: the transcript
/// entry kind it produces, the session state it moves to, or both. Every event type maps to at
/// least one of the two; there is no log-only type (a runtime event the adapter cannot map is
/// logged by the adapter and never yielded, see <see cref="IRuntimeSession"/>). WB-025 builds
/// the actual entries and WB-019 the state machine from these rules.
/// </summary>
internal static class RuntimeEventMap
{
    /// <summary>
    /// The effect of each event type in the ordinary case. <see cref="EffectOf"/> applies the
    /// conditional rules on top of it.
    /// </summary>
    public static IReadOnlyDictionary<Type, RuntimeEventEffect> Effects { get; } = new Dictionary<Type, RuntimeEventEffect>
    {
        [typeof(AssistantText)] = new(TranscriptEntryKind.Assistant, null),
        [typeof(ToolCallStarted)] = new(TranscriptEntryKind.ToolCall, null),
        [typeof(ToolCallFinished)] = new(TranscriptEntryKind.ToolResult, null),
        [typeof(PermissionRequested)] = new(TranscriptEntryKind.Approval, SessionStatus.AwaitingApproval),
        [typeof(PermissionResolved)] = new(TranscriptEntryKind.Approval, SessionStatus.Running),
        [typeof(AwaitingInput)] = new(null, SessionStatus.AwaitingInput),
        [typeof(MemberDispatchStarted)] = new(TranscriptEntryKind.MemberDispatch, null),
        [typeof(MemberDispatchFinished)] = new(TranscriptEntryKind.MemberDispatch, null),
        [typeof(SessionNotice)] = new(TranscriptEntryKind.System, null),
        [typeof(SessionCompleted)] = new(null, SessionStatus.Completed),
        [typeof(SessionFailed)] = new(TranscriptEntryKind.System, SessionStatus.Failed),
    };

    /// <summary>
    /// The effect of one event on a session in state <paramref name="current"/>. The entry kind
    /// is always the type's entry kind. The state change follows these rules:
    /// <list type="bullet">
    /// <item><description>
    /// No event changes the state of a session that is <see cref="SessionStatus.Stopping"/>,
    /// <see cref="SessionStatus.Stopped"/>, <see cref="SessionStatus.Completed"/> or
    /// <see cref="SessionStatus.Failed"/>: Stopping leaves only to Stopped, by the host.
    /// </description></item>
    /// <item><description>
    /// <see cref="PermissionRequested"/> for a kind that <see cref="PermissionKinds.IsAlwaysDenied"/>
    /// changes no state (it is never pending). Otherwise it moves a
    /// <see cref="SessionStatus.Running"/> session to <see cref="SessionStatus.AwaitingApproval"/>.
    /// </description></item>
    /// <item><description>
    /// <see cref="PermissionResolved"/> with <see cref="ApprovalState.Cancelled"/> changes no
    /// state. Any other outcome moves the session to <see cref="SessionStatus.Running"/> only from
    /// <see cref="SessionStatus.AwaitingApproval"/> and only when
    /// <paramref name="otherPendingApprovals"/> is 0.
    /// </description></item>
    /// <item><description>
    /// <see cref="AwaitingInput"/> and <see cref="SessionCompleted"/> move the session to their
    /// state only from <see cref="SessionStatus.Running"/> (2.9 has only Running -> AwaitingInput
    /// and Running -> Completed); from any other state they change nothing.
    /// </description></item>
    /// <item><description>
    /// Every other event moves the session to the state in <see cref="Effects"/>, if any. Of
    /// those, only <see cref="SessionFailed"/> has a state, and 2.9 allows Failed from every state
    /// that reaches this rule (Starting, Running, AwaitingApproval, AwaitingInput).
    /// </description></item>
    /// </list>
    /// So every state change this method returns is an edge of the 2.9 session state machine.
    /// A null <see cref="RuntimeEventEffect.Status"/> means "no state change".
    /// </summary>
    /// <param name="runtimeEvent">The event.</param>
    /// <param name="current">The session's state before the event.</param>
    /// <param name="otherPendingApprovals">
    /// How many of the session's approvals are still pending, not counting the one the event
    /// resolves.
    /// </param>
    public static RuntimeEventEffect EffectOf(RuntimeEvent runtimeEvent, SessionStatus current, int otherPendingApprovals)
    {
        ArgumentNullException.ThrowIfNull(runtimeEvent);
        ArgumentOutOfRangeException.ThrowIfNegative(otherPendingApprovals);

        var effect = Effects[runtimeEvent.GetType()];
        var entryOnly = effect with { Status = null };

        if (current is SessionStatus.Stopping or SessionStatus.Stopped or SessionStatus.Completed or SessionStatus.Failed)
        {
            return entryOnly;
        }

        return runtimeEvent switch
        {
            PermissionRequested requested when PermissionKinds.IsAlwaysDenied(requested.Kind) => entryOnly,
            PermissionRequested => current == SessionStatus.Running ? effect : entryOnly,
            AwaitingInput or SessionCompleted => current == SessionStatus.Running ? effect : entryOnly,
            PermissionResolved { Outcome: ApprovalState.Cancelled } => entryOnly,
            PermissionResolved =>
                current == SessionStatus.AwaitingApproval && otherPendingApprovals == 0 ? effect : entryOnly,
            _ => effect,
        };
    }
}

/// <summary>The effect of one runtime event.</summary>
/// <param name="Entry">The transcript entry kind it produces, or null.</param>
/// <param name="Status">The session state it moves to, or null for no state change.</param>
internal sealed record RuntimeEventEffect(TranscriptEntryKind? Entry, SessionStatus? Status);

using Workbench.Core.Sessions;

namespace Workbench.Core.Runtime;

/// <summary>
/// What each <see cref="RuntimeEvent"/> type does to a session in spec 2.9 terms: the
/// transcript entry kind it produces, the session state it moves to, or both. Tests enforce that
/// every concrete event type is listed and that only <see cref="UnmappedRuntimeEvent"/> maps to
/// nothing. WB-025 builds the actual entries from this table.
/// </summary>
internal static class RuntimeEventMap
{
    public static IReadOnlyDictionary<Type, RuntimeEventEffect> Effects { get; } = new Dictionary<Type, RuntimeEventEffect>
    {
        [typeof(AssistantText)] = new(TranscriptEntryKind.Assistant, null),
        [typeof(ToolCallStarted)] = new(TranscriptEntryKind.ToolCall, null),
        [typeof(ToolCallFinished)] = new(TranscriptEntryKind.ToolResult, null),
        [typeof(PermissionRequested)] = new(TranscriptEntryKind.System, SessionStatus.AwaitingApproval),

        // Back to Running only when the session has no other pending approval (2.9).
        [typeof(PermissionResolved)] = new(TranscriptEntryKind.System, SessionStatus.Running),
        [typeof(AwaitingInput)] = new(null, SessionStatus.AwaitingInput),
        [typeof(MemberDispatchStarted)] = new(TranscriptEntryKind.MemberDispatch, null),
        [typeof(MemberDispatchFinished)] = new(TranscriptEntryKind.MemberDispatch, null),
        [typeof(SessionNotice)] = new(TranscriptEntryKind.System, null),
        [typeof(SessionCompleted)] = new(null, SessionStatus.Completed),
        [typeof(SessionFailed)] = new(TranscriptEntryKind.System, SessionStatus.Failed),
        [typeof(UnmappedRuntimeEvent)] = RuntimeEventEffect.LogOnly,
    };
}

/// <summary>The effect of one runtime event type.</summary>
/// <param name="Entry">The transcript entry kind it produces, or null.</param>
/// <param name="Status">The session state it moves to, or null.</param>
internal sealed record RuntimeEventEffect(TranscriptEntryKind? Entry, SessionStatus? Status)
{
    /// <summary>Logged, never shown, never changes state.</summary>
    public static RuntimeEventEffect LogOnly { get; } = new(null, null);

    public bool IsLogOnly => Entry is null && Status is null;
}

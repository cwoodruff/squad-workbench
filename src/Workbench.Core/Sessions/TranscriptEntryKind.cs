namespace Workbench.Core.Sessions;

/// <summary>
/// The transcript entry kinds of spec 2.9. WB-025 owns the transcript; this enum is the
/// vocabulary the runtime contracts map to.
/// </summary>
public enum TranscriptEntryKind
{
    User = 0,
    Assistant = 1,
    ToolCall = 2,
    ToolResult = 3,
    System = 4,
    MemberDispatch = 5,

    /// <summary>An approval request or its outcome (WB-044). The text carries the approval id, the literal command and paths as the card shows them.</summary>
    Approval = 6,
}

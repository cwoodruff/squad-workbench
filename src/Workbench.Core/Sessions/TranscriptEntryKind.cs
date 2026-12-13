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
}

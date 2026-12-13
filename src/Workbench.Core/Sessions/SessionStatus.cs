namespace Workbench.Core.Sessions;

/// <summary>
/// The session states of spec 2.9. WB-019 owns the state machine; this enum is the vocabulary
/// the runtime contracts map to.
/// </summary>
public enum SessionStatus
{
    Starting = 0,
    Running = 1,
    AwaitingApproval = 2,
    AwaitingInput = 3,
    Stopping = 4,
    Stopped = 5,
    Completed = 6,
    Failed = 7,
}

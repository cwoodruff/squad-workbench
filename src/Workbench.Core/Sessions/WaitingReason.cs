namespace Workbench.Core.Sessions;

/// <summary>
/// Why a session is waiting for the user (spec 2.9). It follows the session's state:
/// <see cref="SessionStatus.AwaitingApproval"/> waits for an approval and
/// <see cref="SessionStatus.AwaitingInput"/> for input. No other state waits.
/// </summary>
public enum WaitingReason
{
    /// <summary>At least one permission request is pending.</summary>
    Approval = 0,

    /// <summary>The agent finished its turn and asked for input.</summary>
    Input = 1,
}

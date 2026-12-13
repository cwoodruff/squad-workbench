namespace Workbench.Core.Sessions;

/// <summary>
/// Why a session ended (spec 2.9). Every terminal state has one, and each reason belongs to
/// exactly one terminal state; <see cref="SessionStateMachine.TerminalStateOf"/> holds the pairing.
/// </summary>
public enum ExitReason
{
    /// <summary>The agent finished its work. Terminal state <see cref="SessionStatus.Completed"/>.</summary>
    Completed = 0,

    /// <summary>The user stopped a started session. Terminal state <see cref="SessionStatus.Stopped"/>.</summary>
    StoppedByUser = 1,

    /// <summary>
    /// The user stopped the session while it was still starting. Terminal state
    /// <see cref="SessionStatus.Failed"/>, reached only from <see cref="SessionStatus.Starting"/>:
    /// spec 2.9 has no Starting -> Stopping edge, so a stop during Starting cancels the start and
    /// the session fails (M1 design review, ruling G3; pending PO decision S3).
    /// </summary>
    StoppedBeforeStart = 2,

    /// <summary>
    /// The runtime could not start the session. Terminal state <see cref="SessionStatus.Failed"/>,
    /// reached only from <see cref="SessionStatus.Starting"/>.
    /// </summary>
    StartFailed = 3,

    /// <summary>The runtime failed after the session started. Terminal state <see cref="SessionStatus.Failed"/>.</summary>
    RuntimeFailed = 4,
}

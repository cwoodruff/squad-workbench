using System.Collections.Frozen;

namespace Workbench.Core.Sessions;

/// <summary>
/// The session state machine of spec 2.9, exactly:
/// <code>
/// Starting -> Running
/// Running -> AwaitingApproval -> Running
/// Running -> AwaitingInput -> Running
/// Running | AwaitingApproval | AwaitingInput -> Stopping -> Stopped
/// Running -> Completed
/// Starting | Running | AwaitingApproval | AwaitingInput -> Failed
/// </code>
/// <see cref="SessionStatus.Completed"/>, <see cref="SessionStatus.Stopped"/> and
/// <see cref="SessionStatus.Failed"/> are terminal: no edge leaves them.
/// </summary>
/// <remarks>
/// There is no Starting -> Stopping edge. A stop during Starting cancels the start, and the
/// session goes Starting -> Failed with <see cref="ExitReason.StoppedBeforeStart"/> (M1 design
/// review, ruling G3). Whether 2.9 should gain Starting -> Stopping is open with the PO (S3); if
/// it does, the edge is added here and nowhere else.
/// </remarks>
public static class SessionStateMachine
{
    /// <summary>Every edge of the 2.9 session state machine, and no other.</summary>
    public static IReadOnlySet<(SessionStatus From, SessionStatus To)> Edges { get; } =
        new (SessionStatus From, SessionStatus To)[]
        {
            (SessionStatus.Starting, SessionStatus.Running),
            (SessionStatus.Running, SessionStatus.AwaitingApproval),
            (SessionStatus.AwaitingApproval, SessionStatus.Running),
            (SessionStatus.Running, SessionStatus.AwaitingInput),
            (SessionStatus.AwaitingInput, SessionStatus.Running),
            (SessionStatus.Running, SessionStatus.Stopping),
            (SessionStatus.AwaitingApproval, SessionStatus.Stopping),
            (SessionStatus.AwaitingInput, SessionStatus.Stopping),
            (SessionStatus.Stopping, SessionStatus.Stopped),
            (SessionStatus.Running, SessionStatus.Completed),
            (SessionStatus.Starting, SessionStatus.Failed),
            (SessionStatus.Running, SessionStatus.Failed),
            (SessionStatus.AwaitingApproval, SessionStatus.Failed),
            (SessionStatus.AwaitingInput, SessionStatus.Failed),
        }.ToFrozenSet();

    /// <summary>True for Completed, Stopped and Failed.</summary>
    public static bool IsTerminal(SessionStatus status) =>
        status is SessionStatus.Completed or SessionStatus.Stopped or SessionStatus.Failed;

    /// <summary>True when <paramref name="from"/> -> <paramref name="to"/> is an edge of 2.9.</summary>
    public static bool CanMove(SessionStatus from, SessionStatus to) => Edges.Contains((from, to));

    /// <summary>The terminal state an exit reason belongs to.</summary>
    public static SessionStatus TerminalStateOf(ExitReason exitReason) => exitReason switch
    {
        ExitReason.Completed => SessionStatus.Completed,
        ExitReason.StoppedByUser => SessionStatus.Stopped,
        ExitReason.StoppedBeforeStart or ExitReason.StartFailed or ExitReason.RuntimeFailed => SessionStatus.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(exitReason), exitReason, "Not an exit reason."),
    };

    /// <summary>
    /// Checks one move and returns the new state. A move is allowed when it is an edge of 2.9 and
    /// <paramref name="exitReason"/> fits it: null for a non-terminal target, and for a terminal
    /// target a reason that belongs to that state. <see cref="ExitReason.StoppedBeforeStart"/> and
    /// <see cref="ExitReason.StartFailed"/> end only a Starting session, and
    /// <see cref="ExitReason.RuntimeFailed"/> only a started one.
    /// </summary>
    /// <exception cref="InvalidSessionTransitionException">The move is not allowed.</exception>
    public static SessionStatus Move(SessionStatus from, SessionStatus to, ExitReason? exitReason = null)
    {
        if (IsTerminal(from))
        {
            throw new InvalidSessionTransitionException(
                from,
                to,
                $"A session in {from} cannot move to {to}: {from} is terminal (spec 2.9).");
        }

        if (!CanMove(from, to))
        {
            throw new InvalidSessionTransitionException(
                from,
                to,
                $"{from} -> {to} is not a transition of the spec 2.9 session state machine.");
        }

        if (!IsTerminal(to))
        {
            if (exitReason is not null)
            {
                throw new InvalidSessionTransitionException(
                    from,
                    to,
                    $"{from} -> {to} does not end the session, so it takes no exit reason (given {exitReason}).");
            }

            return to;
        }

        if (exitReason is not { } reason)
        {
            throw new InvalidSessionTransitionException(
                from,
                to,
                $"{from} -> {to} ends the session and needs an exit reason.");
        }

        if (!Enum.IsDefined(reason) || TerminalStateOf(reason) != to)
        {
            throw new InvalidSessionTransitionException(
                from,
                to,
                $"Exit reason {reason} does not end a session in {to}.");
        }

        var startOnly = reason is ExitReason.StoppedBeforeStart or ExitReason.StartFailed;
        if (startOnly != (from == SessionStatus.Starting))
        {
            throw new InvalidSessionTransitionException(
                from,
                to,
                startOnly
                    ? $"Exit reason {reason} ends only a session that is Starting, not {from}."
                    : $"Exit reason {reason} ends only a started session; a Starting session fails with StartFailed or StoppedBeforeStart.");
        }

        return to;
    }
}

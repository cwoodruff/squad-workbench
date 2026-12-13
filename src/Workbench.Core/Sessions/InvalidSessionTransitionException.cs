namespace Workbench.Core.Sessions;

/// <summary>
/// Thrown when a session is asked to move in a way spec 2.9 does not allow: a pair of states
/// that is not an edge of the state machine, a terminal state without a matching
/// <see cref="ExitReason"/>, or AwaitingApproval with no pending approval.
/// </summary>
public sealed class InvalidSessionTransitionException : InvalidOperationException
{
    public InvalidSessionTransitionException()
    {
    }

    public InvalidSessionTransitionException(string message)
        : base(message)
    {
    }

    public InvalidSessionTransitionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public InvalidSessionTransitionException(SessionStatus from, SessionStatus to, string message)
        : base(message)
    {
        From = from;
        To = to;
    }

    /// <summary>The state the session was in, when known.</summary>
    public SessionStatus? From { get; }

    /// <summary>The state it was asked to move to, when known.</summary>
    public SessionStatus? To { get; }
}

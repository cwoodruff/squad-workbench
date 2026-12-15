namespace Workbench.Core.Sessions;

/// <summary>
/// The domain event a <see cref="Session"/> raises on every state change (spec 2.9, WB-019).
/// </summary>
/// <param name="Id">The session.</param>
/// <param name="From">The state before the change.</param>
/// <param name="To">The state after the change.</param>
/// <param name="At">When the change happened, from the session's clock.</param>
/// <param name="Reason">
/// A short, human-readable cause given by the caller, or null. It is not the exit reason, which
/// is <paramref name="ExitReason"/>.
/// </param>
/// <param name="ExitReason">Why the session ended when <paramref name="To"/> is terminal, otherwise null.</param>
public sealed record SessionStatusChanged(
    SessionId Id,
    SessionStatus From,
    SessionStatus To,
    DateTimeOffset At,
    string? Reason,
    ExitReason? ExitReason);

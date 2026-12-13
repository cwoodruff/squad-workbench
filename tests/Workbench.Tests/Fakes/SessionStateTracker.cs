using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Fakes;

/// <summary>
/// Folds runtime events into session states with <see cref="RuntimeEventMap.EffectOf"/>, the
/// mapping WB-012 defined, and records every transition so tests can assert on them (WB-013).
/// WB-019 owns the real state machine; this is the test-side reading of the same rules.
/// </summary>
/// <remarks>
/// Host-driven transitions, which no runtime event causes, are explicit calls: user input
/// (<see cref="UserInput"/>), and a stop (<see cref="BeginStop"/>, <see cref="EndStop"/>). Every
/// transition, from an event or the host, is checked against the edges of spec 2.9 and an
/// illegal one throws.
/// </remarks>
internal sealed class SessionStateTracker
{
    /// <summary>The edges of the 2.9 session state machine.</summary>
    private static readonly HashSet<(SessionStatus From, SessionStatus To)> Edges =
    [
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
    ];

    private readonly HashSet<ApprovalId> _pending = [];
    private readonly List<SessionTransition> _transitions = [];
    private readonly SessionStatus _initial;

    /// <summary>
    /// Starts in <paramref name="initial"/>. The default is Running, the state a session is in
    /// once <see cref="ISessionRuntime.StartAsync"/> has returned (Starting -> Running is the host's).
    /// </summary>
    public SessionStateTracker(SessionStatus initial = SessionStatus.Running)
    {
        _initial = initial;
        Current = initial;
    }

    public SessionStatus Current { get; private set; }

    /// <summary>The approvals requested and not yet resolved.</summary>
    public int PendingApprovals => _pending.Count;

    public IReadOnlyList<SessionTransition> Transitions => _transitions;

    /// <summary>The initial state, then the state after each transition.</summary>
    public IReadOnlyList<SessionStatus> States => [_initial, .. _transitions.Select(transition => transition.To)];

    /// <summary>Applies one event. Returns its effect.</summary>
    public RuntimeEventEffect Apply(RuntimeEvent runtimeEvent)
    {
        ArgumentNullException.ThrowIfNull(runtimeEvent);

        var others = runtimeEvent is PermissionResolved resolved && _pending.Contains(resolved.ApprovalId)
            ? _pending.Count - 1
            : _pending.Count;
        var effect = RuntimeEventMap.EffectOf(runtimeEvent, Current, others);

        switch (runtimeEvent)
        {
            case PermissionRequested requested when !PermissionKinds.IsAlwaysDenied(requested.Kind):
                _pending.Add(requested.ApprovalId);
                break;
            case PermissionResolved done:
                _pending.Remove(done.ApprovalId);
                break;
        }

        if (effect.Status is { } next && next != Current)
        {
            Move(next, runtimeEvent);
        }

        return effect;
    }

    /// <summary>The host sent input to a session awaiting it.</summary>
    public void UserInput() => Move(SessionStatus.Running, cause: null);

    /// <summary>The host asked the session to stop.</summary>
    public void BeginStop() => Move(SessionStatus.Stopping, cause: null);

    /// <summary>The session's events ended after a stop.</summary>
    public void EndStop() => Move(SessionStatus.Stopped, cause: null);

    public static bool IsEdge(SessionStatus from, SessionStatus to) => Edges.Contains((from, to));

    private void Move(SessionStatus next, RuntimeEvent? cause)
    {
        if (!IsEdge(Current, next))
        {
            throw new InvalidOperationException(
                $"{Current} -> {next} is not an edge of the spec 2.9 session state machine (cause: {cause?.GetType().Name ?? "host"}).");
        }

        if (next == SessionStatus.AwaitingApproval && _pending.Count == 0)
        {
            throw new InvalidOperationException("A session in AwaitingApproval must have at least one pending approval (spec 2.9).");
        }

        _transitions.Add(new SessionTransition(Current, next, cause));
        Current = next;
    }
}

/// <summary>One state change, with the event that caused it, or null when the host did.</summary>
internal sealed record SessionTransition(SessionStatus From, SessionStatus To, RuntimeEvent? Cause);

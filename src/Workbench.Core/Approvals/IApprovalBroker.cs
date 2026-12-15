namespace Workbench.Core.Approvals;

/// <summary>
/// Holds permission requests for a human and returns how each one ended, as an
/// <see cref="ApprovalResolution"/> (spec 2.10). One broker serves every session; WB-035
/// implements it.
/// </summary>
/// <remarks>
/// What the broker guarantees:
/// <list type="bullet">
/// <item><description>
/// It never decides <see cref="ApprovalDecision.AllowOnce"/> on its own. The only way a request
/// is allowed is <see cref="Decide"/> with <see cref="ApprovalDecision.AllowOnce"/> while it is
/// pending.
/// </description></item>
/// <item><description>
/// A request whose kind <see cref="PermissionKinds.IsAlwaysDenied"/> is recorded as
/// <see cref="ApprovalState.Denied"/> and its <see cref="RequestAsync"/> completes with
/// <see cref="ApprovalResolution.Denied"/> (<see cref="ApprovalDecision.Deny"/>,
/// <see cref="ApprovalState.Denied"/>) at once. It never appears in <see cref="Pending"/>, so
/// it cannot be allowed.
/// </description></item>
/// <item><description>
/// Any other request is in <see cref="Pending"/> before <see cref="RequestAsync"/> returns its
/// task, so the adapter can announce it (<see cref="Runtime.PermissionRequested"/>) after the
/// call and a consumer of that event finds it pending.
/// </description></item>
/// <item><description>
/// The resolution it returns is one of the valid pairs on <see cref="ApprovalResolution"/>, and its
/// <see cref="ApprovalResolution.State"/> is the state it recorded for the request, so an expired
/// request (<see cref="ApprovalState.Expired"/>) can be told from a denied one.
/// </description></item>
/// <item><description>
/// Several requests can be pending at once, including several under one session id. Each is
/// identified only by its <see cref="ApprovalRequest.Id"/>.
/// </description></item>
/// <item><description>
/// Safe to call from any thread.
/// </description></item>
/// </list>
/// What the adapter guarantees when it uses the broker:
/// <list type="bullet">
/// <item><description>
/// Every permission request the runtime raises becomes exactly one call to
/// <see cref="RequestAsync"/> with a freshly minted <see cref="ApprovalId"/>.
/// </description></item>
/// <item><description>
/// The runtime's permission handler may have no cancellation token (the Copilot SDK's has none,
/// ADR-0004). The adapter passes a token tied to the session, cancelled by
/// <c>StopAsync</c>, disposal and session failure.
/// </description></item>
/// <item><description>
/// The order is: call <see cref="RequestAsync"/>, yield <see cref="Runtime.PermissionRequested"/>,
/// await the task, yield <see cref="Runtime.PermissionResolved"/>, return the decision to the
/// runtime (see <see cref="Runtime.IRuntimeSession"/>).
/// </description></item>
/// <item><description>
/// <see cref="Runtime.PermissionResolved.Outcome"/> is taken from the resolution's
/// <see cref="ApprovalResolution.State"/>, except that the end of the session always reports
/// <see cref="ApprovalState.Cancelled"/>, and a null result, a null decision or a resolution whose
/// <see cref="ApprovalResolution.IsValid"/> is false is a broker fault reported as
/// <see cref="ApprovalState.Denied"/>.
/// </description></item>
/// <item><description>
/// <b>The only path to allow.</b> The adapter returns allow to the runtime only when
/// <see cref="RequestAsync"/> returned a non-null resolution whose
/// <see cref="ApprovalResolution.Decision"/> is <see cref="ApprovalDecision.AllowOnce"/> and
/// the <see cref="Runtime.PermissionResolved"/> for it was then yielded successfully. Every other
/// exit from the permission handler is deny: any exception anywhere in the handler (mapping the
/// request, minting the id, building the <see cref="ApprovalRequest"/>, calling
/// <see cref="RequestAsync"/>, yielding either event), a null result, a faulted or cancelled
/// task, a null decision, a resolution that is not one of the valid pairs, and cancellation of
/// the session token (SEC-01, SEC-03; ADR-0004
/// <c>HandlerCancellation</c>).
/// </description></item>
/// <item><description>
/// The adapter tests for allow with <c>resolution.Decision == ApprovalDecision.AllowOnce</c> on a
/// non-null resolution (or <see cref="ApprovalDecision.IsAllowOnce"/> on a non-null decision),
/// never with <c>Decision != ApprovalDecision.Deny</c> and never from
/// <see cref="ApprovalResolution.State"/> alone, so a null or unexpected value is a denial. A
/// <see cref="ApprovalState.Allowed"/> state with any decision but
/// <see cref="ApprovalDecision.AllowOnce"/> is a denial. It
/// returns to the runtime allow once or deny only, never a broader approval the runtime offers.
/// </description></item>
/// </list>
/// </remarks>
public interface IApprovalBroker
{
    /// <summary>
    /// Holds a request until a human decides it, the token is cancelled, or the optional
    /// deny-after timeout passes. There is no other timeout.
    /// </summary>
    /// <param name="request">The request. Its id must be valid and not used before.</param>
    /// <param name="ct">
    /// Cancelled when the session stops or fails. The request then leaves
    /// <see cref="Pending"/> as <see cref="ApprovalState.Cancelled"/> and the task completes with
    /// <see cref="ApprovalResolution.Cancelled"/> (<see cref="ApprovalDecision.Deny"/>,
    /// <see cref="ApprovalState.Cancelled"/>); it does not throw.
    /// </param>
    /// <returns>
    /// How the request ended, one of the valid pairs on <see cref="ApprovalResolution"/>:
    /// <see cref="ApprovalResolution.Allowed"/> only when a human chose
    /// <see cref="ApprovalDecision.AllowOnce"/> while it was pending;
    /// <see cref="ApprovalResolution.Denied"/> for a human deny or an always-denied kind (at once);
    /// <see cref="ApprovalResolution.Expired"/> when the deny-after timeout passed;
    /// <see cref="ApprovalResolution.Cancelled"/> when the token was cancelled.
    /// </returns>
    /// <exception cref="ArgumentException">The id is invalid or already used.</exception>
    public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct);

    /// <summary>The requests waiting for a human, oldest first. A snapshot.</summary>
    public IReadOnlyList<ApprovalRequest> Pending { get; }

    /// <summary>
    /// Raised, outside any lock of the broker, after <see cref="Pending"/> changed: a request was
    /// added, or one left it. A handler may read <see cref="Pending"/> but must return quickly. A broker that never changes its list need not implement it.
    /// </summary>
    public event EventHandler? PendingChanged
    {
        add { }
        remove { }
    }

    /// <summary>
    /// Records a human's decision on a pending request and completes its
    /// <see cref="RequestAsync"/>. Ignored when the request is no longer pending (already decided,
    /// cancelled or expired) or unknown, so a decision racing a cancellation is harmless.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="decision"/> is null.</exception>
    public void Decide(ApprovalId id, ApprovalDecision decision);

    /// <summary>
    /// <see cref="Decide"/> that says whether the decision was applied: true when the request was
    /// pending and this call ended it, false when it had already ended (decided, cancelled, expired)
    /// or is unknown. <see cref="ApprovalBroker"/> answers atomically. The default reads
    /// <see cref="Pending"/> first, so it can be wrong in a race with another ending; a broker used by
    /// a human-facing screen implements it.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="decision"/> is null.</exception>
    public bool TryDecide(ApprovalId id, ApprovalDecision decision)
    {
        var wasPending = Pending.Any(request => request.Id == id);
        Decide(id, decision);
        return wasPending;
    }
}

namespace Workbench.Core.Approvals;

/// <summary>
/// Holds permission requests for a human and returns the human's decision (spec 2.10). One
/// broker serves every session; WB-035 implements it.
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
/// <see cref="ApprovalDecision.Deny"/> at once. It never appears in <see cref="Pending"/>, so
/// it cannot be allowed.
/// </description></item>
/// <item><description>
/// Any other request is in <see cref="Pending"/> before <see cref="RequestAsync"/> returns its
/// task, so the adapter can announce it (<see cref="Runtime.PermissionRequested"/>) after the
/// call and a consumer of that event finds it pending.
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
/// <b>The only path to allow.</b> The adapter returns allow to the runtime only when
/// <see cref="RequestAsync"/> returned a non-null <see cref="ApprovalDecision.AllowOnce"/> and
/// the <see cref="Runtime.PermissionResolved"/> for it was then yielded successfully. Every other
/// exit from the permission handler is deny: any exception anywhere in the handler (mapping the
/// request, minting the id, building the <see cref="ApprovalRequest"/>, calling
/// <see cref="RequestAsync"/>, yielding either event), a null result, a faulted or cancelled
/// task, and cancellation of the session token (SEC-01, SEC-03; ADR-0004
/// <c>HandlerCancellation</c>).
/// </description></item>
/// <item><description>
/// The adapter tests for allow with <c>decision == ApprovalDecision.AllowOnce</c> (or
/// <see cref="ApprovalDecision.IsAllowOnce"/> on a non-null decision), never with
/// <c>decision != ApprovalDecision.Deny</c>, so a null or unexpected value is a denial. It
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
    /// <see cref="ApprovalDecision.Deny"/>; it does not throw.
    /// </param>
    /// <returns><see cref="ApprovalDecision.AllowOnce"/> only when a human allowed it.</returns>
    /// <exception cref="ArgumentException">The id is invalid or already used.</exception>
    public Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken ct);

    /// <summary>The requests waiting for a human, oldest first. A snapshot.</summary>
    public IReadOnlyList<ApprovalRequest> Pending { get; }

    /// <summary>
    /// Records a human's decision on a pending request and completes its
    /// <see cref="RequestAsync"/>. Ignored when the request is no longer pending (already decided,
    /// cancelled or expired) or unknown, so a decision racing a cancellation is harmless.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="decision"/> is null.</exception>
    public void Decide(ApprovalId id, ApprovalDecision decision);
}

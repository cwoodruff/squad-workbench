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
/// <see cref="ApprovalDecision.Deny"/> at once. It is never pending, so it cannot be allowed.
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
/// It returns to the runtime exactly the decision it got: allow once or deny, never a broader
/// approval the runtime offers. Any exception from <see cref="RequestAsync"/>, including
/// <see cref="OperationCanceledException"/>, is returned to the runtime as a denial.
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

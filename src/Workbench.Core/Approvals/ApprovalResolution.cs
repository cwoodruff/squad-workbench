namespace Workbench.Core.Approvals;

/// <summary>
/// How one permission request ended, as <see cref="IApprovalBroker.RequestAsync"/> reports it:
/// the decision returned to the runtime and the final <see cref="ApprovalState"/> the broker
/// recorded, read together so the adapter never has to ask the broker afterwards.
/// </summary>
/// <remarks>
/// The valid pairs are:
/// <list type="bullet">
/// <item><description><see cref="ApprovalDecision.AllowOnce"/> with
/// <see cref="ApprovalState.Allowed"/> only.</description></item>
/// <item><description><see cref="ApprovalDecision.Deny"/> with <see cref="ApprovalState.Denied"/>
/// (a human denied it, or its kind is always denied), <see cref="ApprovalState.Expired"/> (the
/// deny-after timeout passed) or <see cref="ApprovalState.Cancelled"/> (the session token was
/// cancelled).</description></item>
/// <item><description>Never <see cref="ApprovalState.Pending"/>.</description></item>
/// </list>
/// The type does not refuse other pairs, so an adapter must not trust a broker to produce only
/// these. Allow is decided only by <c>Decision == ApprovalDecision.AllowOnce</c> on a non-null
/// resolution, never from <see cref="State"/> alone and never by <c>!= Deny</c>; a resolution
/// for which <see cref="IsValid"/> is false is a broker fault and is denied (SEC-01, SEC-03).
/// </remarks>
/// <param name="Decision">The decision returned to the runtime.</param>
/// <param name="State">The final state the broker recorded for the request.</param>
public sealed record ApprovalResolution(ApprovalDecision Decision, ApprovalState State)
{
    /// <summary>A human chose <see cref="ApprovalDecision.AllowOnce"/> while the request was pending.</summary>
    public static ApprovalResolution Allowed { get; } = new(ApprovalDecision.AllowOnce, ApprovalState.Allowed);

    /// <summary>A human denied the request, or its kind is always denied.</summary>
    public static ApprovalResolution Denied { get; } = new(ApprovalDecision.Deny, ApprovalState.Denied);

    /// <summary>The deny-after timeout passed while the request was pending.</summary>
    public static ApprovalResolution Expired { get; } = new(ApprovalDecision.Deny, ApprovalState.Expired);

    /// <summary>The session token was cancelled while the request was pending.</summary>
    public static ApprovalResolution Cancelled { get; } = new(ApprovalDecision.Deny, ApprovalState.Cancelled);

    /// <summary>
    /// True only for the valid pairs listed on the type. False for a null
    /// <see cref="Decision"/>, a Pending or undefined <see cref="State"/>, and any mismatch.
    /// </summary>
    public bool IsValid =>
        (ReferenceEquals(Decision, ApprovalDecision.AllowOnce) && State == ApprovalState.Allowed)
        || (ReferenceEquals(Decision, ApprovalDecision.Deny)
            && State is ApprovalState.Denied or ApprovalState.Expired or ApprovalState.Cancelled);
}

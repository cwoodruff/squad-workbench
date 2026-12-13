namespace Workbench.Core.Approvals;

/// <summary>
/// The approval states of spec 2.9. Every state but <see cref="Allowed"/> is returned to the
/// runtime as <see cref="ApprovalDecision.Deny"/>.
/// </summary>
public enum ApprovalState
{
    /// <summary>Waiting for a human.</summary>
    Pending = 0,

    /// <summary>A human chose <see cref="ApprovalDecision.AllowOnce"/>.</summary>
    Allowed = 1,

    /// <summary>A human chose <see cref="ApprovalDecision.Deny"/>, or the kind is always denied.</summary>
    Denied = 2,

    /// <summary>The optional deny-after timeout passed. Treated as denied.</summary>
    Expired = 3,

    /// <summary>The session stopped or failed while the request was pending. Treated as denied.</summary>
    Cancelled = 4,
}

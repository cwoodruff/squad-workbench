namespace Workbench.Core.Approvals;

/// <summary>
/// Identifies one permission request. The adapter mints a new one for every invocation of the
/// runtime's permission handler (<see cref="New"/>). It is never the session id and never the
/// tool call id: a tool call id can repeat (one <c>curl</c> raised a <c>url</c> and then a
/// <c>shell</c> request with the same tool call id), and several requests can be pending under
/// one session id (ADR-0004, <c>ApprovalRequestKey</c>).
/// </summary>
/// <param name="Value">The underlying value. <see cref="Guid.Empty"/> is not a valid id.</param>
public readonly record struct ApprovalId(Guid Value)
{
    /// <summary>Mints a new, unique id.</summary>
    public static ApprovalId New() => new(Guid.NewGuid());

    /// <summary>False for <c>default(ApprovalId)</c>, which no adapter may use.</summary>
    public bool IsValid => Value != Guid.Empty;

    public override string ToString() => Value.ToString("D");
}

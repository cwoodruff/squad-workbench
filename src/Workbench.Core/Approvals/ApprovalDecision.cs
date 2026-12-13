namespace Workbench.Core.Approvals;

/// <summary>
/// A human's decision on one permission request. There are exactly two:
/// <see cref="AllowOnce"/> and <see cref="Deny"/>. No decision approves a request for a session,
/// a location or permanently, on any runtime, whatever the request offers (SEC-01, D11).
/// </summary>
/// <remarks>
/// A sealed class with a private constructor rather than an enum, so no cast or default value
/// can produce a third decision.
/// </remarks>
public sealed class ApprovalDecision
{
    private ApprovalDecision(bool isAllowOnce, string name)
    {
        IsAllowOnce = isAllowOnce;
        _name = name;
    }

    private readonly string _name;

    /// <summary>Allow this one request. The runtime asks again for the next one.</summary>
    public static ApprovalDecision AllowOnce { get; } = new(isAllowOnce: true, nameof(AllowOnce));

    /// <summary>Deny this request.</summary>
    public static ApprovalDecision Deny { get; } = new(isAllowOnce: false, nameof(Deny));

    /// <summary>True for <see cref="AllowOnce"/>, false for <see cref="Deny"/>.</summary>
    public bool IsAllowOnce { get; }

    public override string ToString() => _name;
}

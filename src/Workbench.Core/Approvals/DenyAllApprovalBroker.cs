namespace Workbench.Core.Approvals;

/// <summary>Denies every request at once and holds none pending. The default until the approval broker of WB-036 exists.</summary>
internal sealed class DenyAllApprovalBroker : IApprovalBroker
{
    public event EventHandler? PendingChanged
    {
        add { }
        remove { }
    }

    public IReadOnlyList<ApprovalRequest> Pending => [];

    public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Id.IsValid)
        {
            throw new ArgumentException("The approval id is not valid.", nameof(request));
        }

        return Task.FromResult(ApprovalResolution.Denied);
    }

    public void Decide(ApprovalId id, ApprovalDecision decision) =>
        throw new InvalidOperationException("There is no pending approval.");
}

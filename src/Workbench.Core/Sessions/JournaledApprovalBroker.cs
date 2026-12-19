using Workbench.Core.Approvals;

namespace Workbench.Core.Sessions;

/// <summary>
/// The broker one session's adapter is given (#180, FR-23): the shared broker, with every request
/// noted in the session's <see cref="TranscriptRecorder"/> before it is registered. The journal then
/// holds every request the broker ever held for the session, with its outcome, even when a decision
/// or a stop overtakes the adapter's <c>PermissionRequested</c> or its <c>PermissionResolved</c> is
/// never published.
/// </summary>
/// <remarks>
/// It decides nothing and changes no outcome: every member but <see cref="RequestAsync"/> is the
/// shared broker's. It fails closed: once the session's journal is closed it refuses a request by
/// throwing, without putting it to the shared broker, so no request can be pending, or allowed,
/// with no journal to record it; the adapter treats the exception as a denial (SEC-01).
/// </remarks>
internal sealed class JournaledApprovalBroker : IApprovalBroker
{
    private readonly IApprovalBroker _inner;
    private readonly TranscriptRecorder _recorder;

    public JournaledApprovalBroker(IApprovalBroker inner, TranscriptRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(recorder);

        _inner = inner;
        _recorder = recorder;
    }

    public event EventHandler? PendingChanged
    {
        add => _inner.PendingChanged += value;
        remove => _inner.PendingChanged -= value;
    }

    public IReadOnlyList<ApprovalRequest> Pending => _inner.Pending;

    public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!_recorder.NoteRegistration(request, out var created))
        {
            throw new InvalidOperationException("The session's journal is closed; the request is not registered.");
        }

        Task<ApprovalResolution> resolution;
        try
        {
            resolution = _inner.RequestAsync(request, ct);
        }
        catch (Exception)
        {
            if (created)
            {
                _recorder.ForgetRegistration(request.Id);
            }

            throw;
        }

        _recorder.NoteRegistered(request.Id, resolution);
        return resolution;
    }

    public void Decide(ApprovalId id, ApprovalDecision decision) => _inner.Decide(id, decision);

    public bool TryDecide(ApprovalId id, ApprovalDecision decision) => _inner.TryDecide(id, decision);
}

using Workbench.Core.Approvals;

namespace Workbench.Tests.Fakes;

/// <summary>
/// An in-memory <see cref="IApprovalBroker"/> that keeps the broker side of the WB-012 contract,
/// for tests that run the fake runtime (WB-013). WB-035 owns the real broker.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><description>A request is in <see cref="Pending"/> before <see cref="RequestAsync"/>
/// returns its task.</description></item>
/// <item><description>A request whose kind <see cref="PermissionKinds.IsAlwaysDenied"/> is never
/// pending: it is recorded as <see cref="ApprovalState.Denied"/> and its task is already complete
/// with <see cref="ApprovalResolution.Denied"/>.</description></item>
/// <item><description>Cancelling the token cancels the request: it leaves
/// <see cref="Pending"/> as <see cref="ApprovalState.Cancelled"/> and the task completes with
/// <see cref="ApprovalResolution.Cancelled"/>, without throwing.</description></item>
/// <item><description>Only <see cref="Decide"/> with <see cref="ApprovalDecision.AllowOnce"/> on a
/// pending request allows it. A decision on a request that is not pending is
/// ignored.</description></item>
/// <item><description><see cref="Expire"/> stands in for the deny-after timeout (WB-045): a
/// pending request leaves <see cref="Pending"/> as <see cref="ApprovalState.Expired"/> and its
/// task completes with <see cref="ApprovalResolution.Expired"/>.</description></item>
/// <item><description>Every task completes with the state recorded in <see cref="StateOf"/>, as
/// one of the valid pairs on <see cref="ApprovalResolution"/>.</description></item>
/// </list>
/// </remarks>
internal sealed class FakeApprovalBroker : IApprovalBroker
{
    private readonly Lock _gate = new();
    private readonly List<Entry> _pending = [];
    private readonly Dictionary<ApprovalId, ApprovalState> _outcomes = [];
    private readonly HashSet<ApprovalId> _used = [];

    public event EventHandler? PendingChanged;

    public IReadOnlyList<ApprovalRequest> Pending
    {
        get
        {
            lock (_gate)
            {
                return [.. _pending.Select(entry => entry.Request)];
            }
        }
    }

    public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Id.IsValid)
        {
            throw new ArgumentException("The approval id is not valid.", nameof(request));
        }

        Entry entry;
        lock (_gate)
        {
            if (!_used.Add(request.Id))
            {
                throw new ArgumentException("The approval id was used before.", nameof(request));
            }

            if (PermissionKinds.IsAlwaysDenied(request.Kind))
            {
                _outcomes[request.Id] = ApprovalState.Denied;
                return Task.FromResult(ApprovalResolution.Denied);
            }

            if (ct.IsCancellationRequested)
            {
                _outcomes[request.Id] = ApprovalState.Cancelled;
                return Task.FromResult(ApprovalResolution.Cancelled);
            }

            entry = new Entry(request);
            _pending.Add(entry);
            _outcomes[request.Id] = ApprovalState.Pending;
        }

        // Registered after the request is pending: a token cancelled in between runs the callback
        // here, synchronously, and the request is cancelled before the task is returned.
        entry.Registration = ct.Register(() => Complete(request.Id, ApprovalState.Cancelled));
        if (!entry.Completion.Task.IsCompleted)
        {
            PendingChanged?.Invoke(this, EventArgs.Empty);
        }

        return entry.Completion.Task;
    }

    public void Decide(ApprovalId id, ApprovalDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        Complete(id, decision == ApprovalDecision.AllowOnce ? ApprovalState.Allowed : ApprovalState.Denied);
    }

    /// <summary>
    /// Expires a pending request, as the deny-after timeout would. Ignored when the request is no
    /// longer pending or unknown, like <see cref="Decide"/>.
    /// </summary>
    public void Expire(ApprovalId id) => Complete(id, ApprovalState.Expired);

    /// <summary>The state of a request this broker has seen, or null for an unknown id.</summary>
    public ApprovalState? StateOf(ApprovalId id)
    {
        lock (_gate)
        {
            return _outcomes.TryGetValue(id, out var state) ? state : null;
        }
    }

    private void Complete(ApprovalId id, ApprovalState state)
    {
        Entry? entry;
        lock (_gate)
        {
            entry = _pending.Find(candidate => candidate.Request.Id == id);
            if (entry is null)
            {
                return;
            }

            _pending.Remove(entry);
            _outcomes[id] = state;
        }

        entry.Registration.Dispose();
        entry.Completion.TrySetResult(state switch
        {
            ApprovalState.Allowed => ApprovalResolution.Allowed,
            ApprovalState.Expired => ApprovalResolution.Expired,
            ApprovalState.Cancelled => ApprovalResolution.Cancelled,
            _ => ApprovalResolution.Denied,
        });
        PendingChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Entry(ApprovalRequest request)
    {
        public ApprovalRequest Request { get; } = request;

        public TaskCompletionSource<ApprovalResolution> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }
    }
}

namespace Workbench.Core.Approvals;

/// <summary>
/// The approval broker (WB-035, spec 2.9 and 2.10): holds each permission request until a human
/// decides it or the session ends, for every session at once.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing is allowed by default.</b> A request leaves <see cref="Pending"/> in exactly one
/// way, and only <see cref="Decide"/> with <see cref="ApprovalDecision.AllowOnce"/> on a pending
/// request produces <see cref="ApprovalResolution.Allowed"/>. Every other exit is a denial:
/// a human deny, an always-denied kind (<see cref="PermissionKinds.IsAlwaysDenied"/>, at once and
/// never pending), cancellation of the session token, and the optional deny-after timeout
/// (<see cref="ApprovalState.Expired"/>, WB-045). The class has no member that allows a request
/// except <see cref="Decide"/>.
/// </para>
/// <para>
/// Requests are keyed by <see cref="ApprovalRequest.Id"/> alone, never by session id or tool call
/// id, so several can be pending under one session and across sessions, each answered on its own.
/// The task of a request is completed outside the lock and runs its continuations asynchronously,
/// so a decision never runs adapter code on the caller's thread.
/// </para>
/// <para>
/// The moves of the owning session (Running to AwaitingApproval and back) are not made here: the
/// adapter yields <c>PermissionRequested</c> and <c>PermissionResolved</c> and the transcript
/// recorder applies them, with one approval counted per request (spec 2.9).
/// </para>
/// </remarks>
public sealed class ApprovalBroker : IApprovalBroker
{
    private readonly Lock _gate = new();
    private readonly List<Entry> _pending = [];
    private readonly HashSet<ApprovalId> _used = [];
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan?> _denyAfter;

    /// <summary>A broker with no timeout: an approval stays pending until it is decided or cancelled.</summary>
    public ApprovalBroker()
        : this(TimeProvider.System, static () => null)
    {
    }

    /// <summary>
    /// A broker that expires a request nobody answered (WB-045).
    /// </summary>
    /// <param name="time">The clock the timeout runs on.</param>
    /// <param name="denyAfter">
    /// Read when each request arrives: how long it may wait, or null for no timeout (the default
    /// setting). A value outside the setting's range is treated as no timeout. The only thing the
    /// timeout does is end the request as <see cref="ApprovalState.Expired"/>, a denial: nothing
    /// here can allow.
    /// </param>
    public ApprovalBroker(TimeProvider time, Func<TimeSpan?> denyAfter)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(denyAfter);

        _time = time;
        _denyAfter = denyAfter;
    }

    /// <inheritdoc />
    public event EventHandler? PendingChanged;

    /// <inheritdoc />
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

    /// <inheritdoc />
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
                return Task.FromResult(ApprovalResolution.Denied);
            }

            if (ct.IsCancellationRequested)
            {
                return Task.FromResult(ApprovalResolution.Cancelled);
            }

            var timeout = Timeout();
            if (timeout is { } wait)
            {
                request = request with { ExpiresAt = _time.GetUtcNow() + wait };
            }

            entry = new Entry(request);
            _pending.Add(entry);
            if (timeout is { } due)
            {
                var id = request.Id;
                entry.Timer = _time.CreateTimer(_ => Expire(id), null, due, System.Threading.Timeout.InfiniteTimeSpan);
            }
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

    /// <inheritdoc />
    public void Decide(ApprovalId id, ApprovalDecision decision) => _ = TryDecide(id, decision);

    /// <inheritdoc />
    public bool TryDecide(ApprovalId id, ApprovalDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        return Complete(id, ReferenceEquals(decision, ApprovalDecision.AllowOnce) ? ApprovalState.Allowed : ApprovalState.Denied);
    }

    /// <summary>
    /// Ends a pending request as <see cref="ApprovalState.Expired"/>, a denial. The one automatic
    /// outcome there is (WB-045); there is no automatic allow. Ignored when the request is no
    /// longer pending.
    /// </summary>
    internal void Expire(ApprovalId id) => Complete(id, ApprovalState.Expired);

    private bool Complete(ApprovalId id, ApprovalState state)
    {
        Entry? entry;
        lock (_gate)
        {
            entry = _pending.Find(candidate => candidate.Request.Id == id);
            if (entry is null)
            {
                return false;
            }

            _pending.Remove(entry);
        }

        entry.Registration.Dispose();
        entry.Timer?.Dispose();
        entry.Completion.TrySetResult(state switch
        {
            ApprovalState.Allowed => ApprovalResolution.Allowed,
            ApprovalState.Expired => ApprovalResolution.Expired,
            ApprovalState.Cancelled => ApprovalResolution.Cancelled,
            _ => ApprovalResolution.Denied,
        });
        PendingChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private TimeSpan? Timeout()
    {
        TimeSpan? configured;
        try
        {
            configured = _denyAfter();
        }
#pragma warning disable CA1031 // A failing setting source means no timeout, never an automatic outcome.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }

        return configured is { } value && value >= Settings.WorkbenchSettings.MinDenyAfterTimeout && value <= Settings.WorkbenchSettings.MaxDenyAfterTimeout
            ? value
            : null;
    }

    private sealed class Entry(ApprovalRequest request)
    {
        public ApprovalRequest Request { get; } = request;

        public TaskCompletionSource<ApprovalResolution> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationTokenRegistration Registration { get; set; }

        public ITimer? Timer { get; set; }
    }
}

namespace Workbench.Core.Sessions;

/// <summary>
/// One agent session (spec 2.9, FR-03): its identity, where it runs, which agent and model it
/// uses, its state and its timestamps. Every state change goes through
/// <see cref="SessionStateMachine"/>, so an illegal one throws
/// <see cref="InvalidSessionTransitionException"/> and leaves the session unchanged, and every
/// legal one raises <see cref="StatusChanged"/>.
/// </summary>
/// <remarks>
/// Not thread-safe. Its owner (the session host, WB-027) serializes every call to it.
/// </remarks>
internal sealed class Session
{
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates a session in <see cref="SessionStatus.Starting"/>.</summary>
    /// <param name="id">The session's id. It must be valid.</param>
    /// <param name="workingDirectory">The folder the session runs in.</param>
    /// <param name="prompt">The prompt the session was started with (the 2.11 prompt summary).</param>
    /// <param name="timeProvider">The clock for every timestamp.</param>
    public Session(SessionId id, string workingDirectory, string prompt, TimeProvider timeProvider)
    {
        if (!id.IsValid)
        {
            throw new ArgumentException("A session needs a valid id, not default(SessionId).", nameof(id));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _timeProvider = timeProvider;
        Id = id;
        WorkingDirectory = workingDirectory;
        Prompt = prompt;
        Status = SessionStatus.Starting;
        CreatedAt = timeProvider.GetUtcNow();
        LastActivityAt = CreatedAt;
    }

    /// <summary>Raised after every state change, once per change.</summary>
    public event EventHandler<SessionStatusChanged>? StatusChanged;

    public SessionId Id { get; }

    public string WorkingDirectory { get; }

    /// <summary>The repository the working directory belongs to, or null when it is in none.</summary>
    public string? RepositoryRoot { get; init; }

    public ProjectKind ProjectKind { get; init; }

    /// <summary>The agent the user asked for, or null for the default.</summary>
    public string? RequestedAgent { get; init; }

    /// <summary>The agent the runtime is using, once it is known.</summary>
    public string? EffectiveAgent { get; private set; }

    /// <summary>The model the user asked for, or null for the default.</summary>
    public string? Model { get; init; }

    public string Prompt { get; }

    /// <summary>The runtime's own id for the session, once the runtime has started it.</summary>
    public string? RuntimeSessionId { get; private set; }

    public SessionStatus Status { get; private set; }

    public DateTimeOffset CreatedAt { get; }

    /// <summary>When the session reached a terminal state, or null while it has not.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>The last state change, approval or <see cref="RecordActivity"/>.</summary>
    public DateTimeOffset LastActivityAt { get; private set; }

    /// <summary>Why the session ended, or null while it has not.</summary>
    public ExitReason? ExitReason { get; private set; }

    /// <summary>What the session is waiting for, which follows from its state; null when it is not waiting.</summary>
    public WaitingReason? WaitingReason => Status switch
    {
        SessionStatus.AwaitingApproval => Sessions.WaitingReason.Approval,
        SessionStatus.AwaitingInput => Sessions.WaitingReason.Input,
        _ => null,
    };

    /// <summary>
    /// How many permission requests are pending. Stopping, or any terminal state, cancels them
    /// and resets this to 0 (spec 2.9).
    /// </summary>
    public int PendingApprovalCount { get; private set; }

    public bool IsTerminal => SessionStateMachine.IsTerminal(Status);

    /// <summary>
    /// True when the session needs the user: it is awaiting approval or input, or it has a pending
    /// approval in any state. The last case keeps a request that arrives while the session is
    /// AwaitingInput visible (WB-012 advisory to WB-019 and WB-036).
    /// </summary>
    public bool NeedsYou =>
        Status is SessionStatus.AwaitingApproval or SessionStatus.AwaitingInput || PendingApprovalCount > 0;

    /// <summary>
    /// Moves the session to <paramref name="next"/> and raises <see cref="StatusChanged"/>.
    /// </summary>
    /// <param name="next">The new state.</param>
    /// <param name="exitReason">
    /// Required when <paramref name="next"/> is terminal, and must belong to it; null otherwise.
    /// See <see cref="SessionStateMachine.Move"/>.
    /// </param>
    /// <param name="reason">An optional, human-readable cause carried on the event.</param>
    /// <returns>The event that was raised.</returns>
    /// <exception cref="InvalidSessionTransitionException">
    /// The move is not allowed by spec 2.9, or <paramref name="next"/> is AwaitingApproval and no
    /// approval is pending. The session is unchanged.
    /// </exception>
    public SessionStatusChanged TransitionTo(SessionStatus next, ExitReason? exitReason = null, string? reason = null)
    {
        var from = Status;
        SessionStateMachine.Move(from, next, exitReason);

        if (next == SessionStatus.AwaitingApproval && PendingApprovalCount == 0)
        {
            throw new InvalidSessionTransitionException(
                from,
                next,
                "A session in AwaitingApproval must have at least one pending approval (spec 2.9).");
        }

        var at = _timeProvider.GetUtcNow();
        Status = next;
        LastActivityAt = at;

        if (next == SessionStatus.Stopping || SessionStateMachine.IsTerminal(next))
        {
            PendingApprovalCount = 0;
        }

        if (SessionStateMachine.IsTerminal(next))
        {
            EndedAt = at;
            ExitReason = exitReason;
        }

        var change = new SessionStatusChanged(Id, from, next, at, reason, exitReason);
        StatusChanged?.Invoke(this, change);
        return change;
    }

    /// <summary>
    /// Counts a new pending approval. A session that is stopping or has ended takes no new
    /// approvals: the call returns false and the caller cancels the request.
    /// </summary>
    public bool AddPendingApproval()
    {
        if (IsClosed)
        {
            return false;
        }

        PendingApprovalCount++;
        LastActivityAt = _timeProvider.GetUtcNow();
        return true;
    }

    /// <summary>
    /// Counts one pending approval as resolved. It does not change the state: leaving
    /// AwaitingApproval is the caller's move, through <c>RuntimeEventMap.EffectOf</c>. Returns false,
    /// changing nothing, when the session is stopping or has ended, since its approvals were
    /// already cancelled.
    /// </summary>
    /// <exception cref="InvalidOperationException">No approval is pending on an open session.</exception>
    public bool ResolvePendingApproval()
    {
        if (IsClosed)
        {
            return false;
        }

        if (PendingApprovalCount == 0)
        {
            throw new InvalidOperationException($"Session {Id} has no pending approval to resolve.");
        }

        PendingApprovalCount--;
        LastActivityAt = _timeProvider.GetUtcNow();
        return true;
    }

    /// <summary>Records the runtime's id for the session. It can be set once.</summary>
    public void AttachRuntimeSession(string runtimeSessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeSessionId);
        if (RuntimeSessionId is not null)
        {
            throw new InvalidOperationException($"Session {Id} already has runtime session id {RuntimeSessionId}.");
        }

        RuntimeSessionId = runtimeSessionId;
    }

    /// <summary>Records the agent the runtime resolved, or null when it fell back to none.</summary>
    public void SetEffectiveAgent(string? effectiveAgent) => EffectiveAgent = effectiveAgent;

    /// <summary>Marks activity that changes no state, such as transcript output.</summary>
    public void RecordActivity() => LastActivityAt = _timeProvider.GetUtcNow();

    private bool IsClosed => Status == SessionStatus.Stopping || IsTerminal;
}

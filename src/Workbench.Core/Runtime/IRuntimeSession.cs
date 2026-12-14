namespace Workbench.Core.Runtime;

/// <summary>
/// One running agent session, started by <see cref="ISessionRuntime.StartAsync"/> (spec 2.10).
/// </summary>
/// <remarks>
/// What every adapter must guarantee:
/// <list type="bullet">
/// <item><description>
/// <b>Ordering.</b> <see cref="Events"/> yields events in the order the runtime emitted them,
/// with <see cref="RuntimeEvent.Sequence"/> starting at 1 and increasing by 1, with no gaps.
/// A <see cref="ToolCallFinished"/> never comes before the <see cref="ToolCallStarted"/> with
/// the same tool call id, and a <see cref="MemberDispatchFinished"/> never before its
/// <see cref="MemberDispatchStarted"/>.
/// </description></item>
/// <item><description>
/// <b>Permission requests.</b> For each request the runtime raises, in this order: the adapter
/// mints an <see cref="Approvals.ApprovalId"/> and calls
/// <see cref="Approvals.IApprovalBroker.RequestAsync"/>, which registers the request in
/// <see cref="Approvals.IApprovalBroker.Pending"/> before it returns its task (a request whose
/// kind is always denied is never registered; its task is already complete with
/// <see cref="Approvals.ApprovalResolution.Denied"/>); then yields <see cref="PermissionRequested"/>;
/// then awaits the task; then yields <see cref="PermissionResolved"/>, whose outcome is the
/// resolution's <see cref="Approvals.ApprovalResolution.State"/>; then returns the decision to
/// the runtime. So a <see cref="PermissionRequested"/> consumer always finds the request in
/// <see cref="Approvals.IApprovalBroker.Pending"/> unless it has already been resolved.
/// </description></item>
/// <item><description>
/// <b>Termination.</b> At most one terminal event (<see cref="SessionCompleted"/> or
/// <see cref="SessionFailed"/>) is yielded, it is always the last event, and the sequence then
/// ends. Every <see cref="PermissionResolved"/> is yielded before the terminal event, including
/// a <see cref="Approvals.ApprovalState.Cancelled"/> one for each request the end of the session
/// cancels (the end of a session yields only Cancelled; <see cref="Approvals.ApprovalState.Expired"/>
/// comes only from the optional deny-after timeout, while the session runs). After
/// <see cref="StopAsync"/> or <see cref="IAsyncDisposable.DisposeAsync"/> the adapter yields a
/// <see cref="PermissionResolved"/> with <see cref="Approvals.ApprovalState.Cancelled"/> for
/// each approval still pending, then the sequence ends without a terminal event; the Sessions
/// module records the session as stopped.
/// </description></item>
/// <item><description>
/// <b>Unknown input.</b> A runtime event the adapter cannot map to one of the
/// <see cref="RuntimeEvent"/> types is logged by the adapter, through its own injected logger
/// (type and ids only), and never yielded. It never ends the session, never changes its state
/// and never counts as an approval or a decision (ADR-0004, <c>EventStream</c>).
/// </description></item>
/// <item><description>
/// <b>Threading.</b> Events are produced on background threads. Members may be called from any
/// thread.
/// </description></item>
/// <item><description>
/// <b>Untrusted text.</b> Every string in an event comes from the runtime or the model and is
/// untrusted (SEC-10, SEC-11).
/// </description></item>
/// </list>
/// </remarks>
public interface IRuntimeSession : IAsyncDisposable
{
    /// <summary>
    /// The runtime's identifier for this session. Every <see cref="Approvals.ApprovalRequest"/>
    /// the session raises carries it. Several approvals can be pending at once under it.
    /// </summary>
    public string SessionId { get; }

    /// <summary>
    /// The session's events. It may be enumerated once; a second enumeration throws
    /// <see cref="InvalidOperationException"/>. Events produced before enumeration starts are
    /// buffered, not dropped.
    /// </summary>
    /// <remarks>
    /// Cancelling the enumeration (for example through <c>WithCancellation</c>) stops the
    /// enumeration only. It does not stop the session or decide any pending approval.
    /// </remarks>
    public IAsyncEnumerable<RuntimeEvent> Events { get; }

    /// <summary>
    /// Sends user input to the session.
    /// </summary>
    /// <param name="input">The text the user typed. Sent as is.</param>
    /// <param name="ct">Cancels the send only, not the session or the turn it starts.</param>
    /// <exception cref="NotSupportedException">
    /// The session is in a turn and <see cref="RuntimeCapabilities.Steering"/> is false.
    /// </exception>
    /// <exception cref="InvalidOperationException">The session has ended.</exception>
    public Task SendAsync(string input, CancellationToken ct);

    /// <summary>
    /// Stops the session: cancels every pending approval it raised (each is denied to the
    /// runtime, spec 2.9), ends the runtime and every process in <see cref="ProcessIds"/>, then
    /// ends <see cref="Events"/>. Idempotent.
    /// </summary>
    /// <param name="ct">
    /// Bounds the graceful stop. When it is cancelled, the adapter ends the processes forcibly
    /// and still returns only once they have ended. It never leaves a process running.
    /// </param>
    public Task StopAsync(CancellationToken ct);

    /// <summary>
    /// The operating system process ids of the runtime and its descendants, for the journal
    /// and orphan reaping. Empty when <see cref="RuntimeCapabilities.ProcessIds"/> is false: an
    /// empty collection then means "unknown", not "no processes" (ADR-0004).
    /// </summary>
    public IReadOnlyCollection<int> ProcessIds { get; }

    /// <summary>
    /// The agent the runtime reported it is using, next to the one that was requested (WB-024).
    /// When the requested agent was not available, <see cref="AgentResolution.FellBack"/> is true
    /// and the caller says so. Never guessed: with no request, Requested is null.
    /// </summary>
    public AgentResolution Agent { get; }
}

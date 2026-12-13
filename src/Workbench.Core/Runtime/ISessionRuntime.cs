namespace Workbench.Core.Runtime;

/// <summary>
/// Starts agent sessions on one agent runtime (spec 2.10). Everything after milestone M0 is
/// written against this interface, so only adapter code depends on the runtime that was chosen
/// (ADR-0004). This contract, and every type it exposes, references no SDK package (NFR-08).
/// </summary>
/// <remarks>
/// What every adapter must guarantee:
/// <list type="bullet">
/// <item><description>
/// <see cref="Capabilities"/> is fixed for the lifetime of the instance and reports as
/// unsupported every capability that has not been proven on the runtime (ADR-0004).
/// </description></item>
/// <item><description>
/// Every permission request the runtime raises for a session is put to that session's
/// <see cref="SessionStartRequest.ApprovalBroker"/>. The adapter never decides a request on the
/// human's behalf, never returns a decision other than allow once or deny to the runtime, and
/// never starts the runtime with a flag or setting that opens a permission gate (SEC-01, SEC-02).
/// </description></item>
/// <item><description>
/// The only path to allow is a non-null <see cref="Approvals.ApprovalResolution"/> whose
/// decision is <see cref="Approvals.ApprovalDecision.AllowOnce"/>, returned by
/// <see cref="Approvals.IApprovalBroker.RequestAsync"/>, followed by a successful
/// yield of the matching <see cref="PermissionResolved"/>. Every other exit from the permission
/// handler is deny: any exception anywhere in it (mapping, id minting, building the request,
/// yielding events), a null, faulted or cancelled result, a null decision, a resolution that is
/// not a valid pair, and cancellation. The adapter tests
/// <c>resolution.Decision == ApprovalDecision.AllowOnce</c> for allow, never
/// <c>Decision != Deny</c> and never the state alone
/// (details on <see cref="Approvals.IApprovalBroker"/>).
/// </description></item>
/// <item><description>
/// Safe to call from any thread. Methods do not marshal to a UI thread.
/// </description></item>
/// </list>
/// </remarks>
public interface ISessionRuntime
{
    /// <summary>
    /// What this runtime can do. The UI hides or disables what it cannot do and says why.
    /// </summary>
    public RuntimeCapabilities Capabilities { get; }

    /// <summary>
    /// Starts a new session and returns once the runtime has accepted it.
    /// </summary>
    /// <param name="request">What to start and where. Validated before anything is started.</param>
    /// <param name="ct">
    /// Cancels the start only, not the session it returns. When it is cancelled before the
    /// method returns, the adapter ends any process it started for this request, leaves nothing
    /// running and throws <see cref="OperationCanceledException"/>.
    /// </param>
    /// <returns>The running session. The caller owns it and must dispose it.</returns>
    /// <exception cref="NotSupportedException">
    /// The request asks for something <see cref="Capabilities"/> reports as unsupported, for
    /// example a model when <see cref="RuntimeCapabilities.ModelSelection"/> is false. Thrown
    /// before anything is started.
    /// </exception>
    /// <exception cref="RuntimeStartException">
    /// The runtime could not be started, or a start would break a security requirement (for
    /// example a permission-opening flag or a runtime override in the environment, SEC-02).
    /// Nothing is left running.
    /// </exception>
    public Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct);
}

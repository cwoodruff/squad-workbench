using System.Collections.Frozen;
using Workbench.Core.Approvals;

namespace Workbench.Core.Runtime;

/// <summary>
/// What an adapter can do (spec 2.10). The UI hides or disables what the runtime cannot do and
/// says why.
/// </summary>
/// <remarks>
/// Every capability defaults to unsupported. An adapter sets a capability only when it has been
/// proven on that runtime; an unverified capability is reported as unsupported (ADR-0004).
/// There is deliberately no capability for session-scoped or permanent approvals: decisions are
/// allow once or deny on every runtime (SEC-01, D11), see <see cref="ApprovalDecision"/>.
/// </remarks>
public sealed record RuntimeCapabilities
{
    /// <summary>A runtime that can do nothing beyond the contract's minimum.</summary>
    public static RuntimeCapabilities None { get; } = new();

    /// <summary>
    /// The runtime raises permission requests the host can hold for a human. The runtime, not
    /// the host, decides which tool calls raise one; the host decides every request it receives.
    /// </summary>
    public bool Approvals { get; init; }

    /// <summary>
    /// The permission kinds proven to reach the host's handler. A kind not in this set may
    /// still arrive and is still put to the broker; the UI must not claim it is gated.
    /// <see cref="PermissionKind.Unknown"/> is never in this set.
    /// </summary>
    public IReadOnlySet<PermissionKind> VerifiedPermissionKinds { get; init; } = FrozenSet<PermissionKind>.Empty;

    /// <summary>A permission request carries the literal command line.</summary>
    public bool LiteralCommand { get; init; }

    /// <summary>
    /// A permission request carries paths resolved by the runtime. When false, paths are the
    /// runtime's parse of the command text: hints, not a containment guarantee.
    /// </summary>
    public bool ResolvedPaths { get; init; }

    /// <summary>
    /// The runtime tells the permission handler when the request is abandoned. When false, the
    /// adapter ties each held request to session cancellation itself.
    /// </summary>
    public bool HandlerCancellation { get; init; }

    /// <summary>Input can be sent while a turn is running.</summary>
    public bool Steering { get; init; }

    /// <summary>A model can be requested through <see cref="SessionStartRequest.Model"/>.</summary>
    public bool ModelSelection { get; init; }

    /// <summary>An agent mode can be selected.</summary>
    public bool ModeSelection { get; init; }

    /// <summary>How far events can be attributed to a team member.</summary>
    public MemberAttribution MemberAttribution { get; init; }

    /// <summary>
    /// <see cref="IRuntimeSession.ProcessIds"/> holds the runtime's process ids. When false it
    /// is always empty.
    /// </summary>
    public bool ProcessIds { get; init; }
}

/// <summary>How far a runtime's events can be attributed to the team member that caused them.</summary>
public enum MemberAttribution
{
    /// <summary>
    /// No attribution. <see cref="RuntimeEvent.Member"/> is always null and means
    /// "unattributed", not "the coordinator".
    /// </summary>
    None = 0,

    /// <summary>
    /// Which dispatch an event belongs to is reliable (<see cref="RuntimeMember.AgentId"/>), but
    /// the member name is model-supplied and untrusted (ADR-0004, the Copilot SDK route).
    /// </summary>
    Partial = 1,

    /// <summary>The runtime itself identifies the member by its roster name.</summary>
    Full = 2,
}

namespace Workbench.Core.Approvals;

/// <summary>
/// A permission request held for a human (spec 2.9, Approval). The adapter builds it from the
/// runtime's request; every string in it is untrusted (SEC-10, SEC-11).
/// </summary>
/// <remarks>
/// There is no member field. The runtime reports the root session for every member's request,
/// so the Sessions module attributes a request through <see cref="ToolCallId"/> and the events
/// it has seen, showing "unknown member" until one arrives (ADR-0004, <c>MemberAttribution</c>).
/// </remarks>
public sealed record ApprovalRequest
{
    /// <summary>Minted by the adapter for this handler invocation.</summary>
    public required ApprovalId Id { get; init; }

    /// <summary>The runtime session id (<see cref="Runtime.IRuntimeSession.SessionId"/>).</summary>
    public required string SessionId { get; init; }

    /// <summary>
    /// The tool call the request belongs to, or null. For correlation and attribution only: it
    /// can repeat across requests and never identifies one.
    /// </summary>
    public string? ToolCallId { get; init; }

    /// <summary>The kind of permission. <see cref="PermissionKind.Unknown"/> is always denied.</summary>
    public required PermissionKind Kind { get; init; }

    /// <summary>The kind exactly as the runtime named it, for display and the journal.</summary>
    public required string RuntimeKind { get; init; }

    /// <summary>A short title from the runtime.</summary>
    public required string Title { get; init; }

    /// <summary>
    /// The literal command line, or the target (for example the URL), exactly as the runtime
    /// sent it. Null only when the runtime sent none.
    /// </summary>
    public string? CommandOrTarget { get; init; }

    /// <summary>
    /// Paths the runtime associates with the request. Unless
    /// <see cref="Runtime.RuntimeCapabilities.ResolvedPaths"/> is true these are the runtime's
    /// parse of the command text: hints, relative paths stay relative, not a containment
    /// guarantee.
    /// </summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>URLs the runtime associates with the request. Hints, like <see cref="Paths"/>.</summary>
    public IReadOnlyList<string> Urls { get; init; } = [];

    /// <summary>
    /// What a <c>write</c> or <c>mcp</c> request writes or sends, or null when the runtime sent none
    /// (spec 2.9, 2.11). Always null for the other kinds, which have no payload.
    /// </summary>
    public ApprovalPayload? Payload { get; init; }

    /// <summary>
    /// Every file edit of a <c>write</c> request, whichever source is the payload, so the card shows
    /// every path the request writes, moves, creates or deletes (spec 2.11). Empty when none was sent.
    /// </summary>
    public IReadOnlyList<ApprovalFileEdit> FileEdits { get; init; } = [];

    /// <summary><c>write</c>: true when the runtime asks to write outside the sandbox (spec 2.11).</summary>
    public bool SandboxBypassRequested { get; init; }

    /// <summary><c>write</c>: the runtime's reason for the bypass, agent text, or null.</summary>
    public string? SandboxBypassReason { get; init; }

    /// <summary>
    /// <c>mcp</c>: the server's label from the runtime's connector catalog, or null. Shown next to the
    /// server name, never in its place: the server name in <see cref="CommandOrTarget"/> is the identity.
    /// </summary>
    public string? ServerDisplayName { get; init; }

    /// <summary>
    /// True when the adapter refused the request unseen (over-long field, payload over the ceiling,
    /// malformed file edit): it was denied without a card, so no payload was shown and no button was
    /// offered. The journal says so instead of "not sent by the runtime" (spec 2.9).
    /// </summary>
    public bool RefusedUnseen { get; init; }

    /// <summary>
    /// True when the request can only be denied: a <c>write</c> or <c>mcp</c> request whose runtime sent
    /// no payload (spec 2.11). Worked out from the kind, so a request built without a payload fails closed.
    /// </summary>
    public bool IsDenyOnly => Kind is PermissionKind.Write or PermissionKind.Mcp && Payload is null;

    /// <summary>
    /// <see cref="CommandOrTarget"/> for display: control characters shown visibly, nothing cut.
    /// Null when the runtime sent none, which a card shows as "not supplied by the runtime".
    /// </summary>
    public string? CommandDisplay => CommandOrTarget is null ? null : ApprovalText.MakeVisible(CommandOrTarget);

    /// <summary>
    /// When the broker will expire the request (a denial) if nobody answers, or null when no
    /// timeout is set (WB-045). The broker sets it on the request it holds, so read it from
    /// <see cref="IApprovalBroker.Pending"/>; a request that has not been through a broker has none.
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>When the adapter received the request.</summary>
    public required DateTimeOffset RequestedAt { get; init; }
}

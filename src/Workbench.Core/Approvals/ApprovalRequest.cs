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

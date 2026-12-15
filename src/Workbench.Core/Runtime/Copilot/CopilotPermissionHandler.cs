using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;

// GHCP001: PermissionDecision is the SDK's own decision type and the only way to answer
// OnPermissionRequest; the SDK marks it experimental. SDK 1.0.29 is pinned (ADR-0004).
#pragma warning disable GHCP001

namespace Workbench.Core.Runtime.Copilot;

/// <summary>
/// The SDK permission handler (SEC-02, ADR-0004 "Approvals"). It never allows by default: the
/// request is allowed once, and only once, when the broker returns a valid allow-once resolution
/// and the matching <see cref="PermissionResolved"/> event was published. Every other exit is a
/// rejection.
/// </summary>
/// <remarks>
/// SDK 1.0.29 passes the handler no cancellation token, so the handler owns one: it is cancelled
/// when the session stops, which resolves a pending request as a rejection.
/// </remarks>
internal sealed class CopilotPermissionHandler
{
    private const int MaxTextLength = 2000;
    private const string RejectFeedback = "The Workbench did not approve this action.";

    private readonly Func<Func<long, RuntimeEvent>, bool> _publishFactory;
    private readonly string _sessionId;
    private readonly IApprovalBroker _broker;
    private readonly TimeProvider _time;
    private readonly CancellationToken _sessionToken;

    public CopilotPermissionHandler(
        string sessionId,
        IApprovalBroker broker,
        Func<Func<long, RuntimeEvent>, bool> publish,
        TimeProvider time,
        CancellationToken sessionToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionId);
        ArgumentNullException.ThrowIfNull(broker);
        ArgumentNullException.ThrowIfNull(publish);
        ArgumentNullException.ThrowIfNull(time);

        _sessionId = sessionId;
        _broker = broker;
        _publishFactory = publish;
        _time = time;
        _sessionToken = sessionToken;
    }

    public async Task<PermissionDecision> HandleAsync(PermissionRequest request, PermissionInvocation invocation)
    {
        try
        {
            return await DecideAsync(request).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Every failure rejects. The exception is not logged: it can carry request content.
            return PermissionDecision.Reject(RejectFeedback);
        }
    }

    private async Task<PermissionDecision> DecideAsync(PermissionRequest request)
    {
        if (request is null || _sessionToken.IsCancellationRequested)
        {
            return PermissionDecision.Reject(RejectFeedback);
        }

        // The user must approve the whole action: a field that decides what runs is never cut.
        // An over-long one is rejected without asking (SEC-01/SEC-02).
        if (ExceedsLimit(request))
        {
            return PermissionDecision.Reject(RejectFeedback);
        }

        var kind = PermissionKinds.FromWireName(request.Kind);
        var id = ApprovalId.New();
        var toolCallId = ToolCallIdOf(request);
        var approval = new ApprovalRequest
        {
            Id = id,
            SessionId = _sessionId,
            ToolCallId = toolCallId,
            Kind = kind,
            RuntimeKind = Bound(request.Kind),
            Title = TitleOf(request, kind),
            CommandOrTarget = TargetOf(request),
            Paths = PathsOf(request),
            Urls = UrlsOf(request),
            RequestedAt = _time.GetUtcNow(),
        };

        if (!_publishFactory(seq => new PermissionRequested
        {
            Sequence = seq,
            Timestamp = _time.GetUtcNow(),
            ApprovalId = id,
            ToolCallId = toolCallId,
            Kind = kind,
            Request = approval,
        }))
        {
            return PermissionDecision.Reject(RejectFeedback);
        }

        ApprovalResolution? resolution;
        try
        {
            resolution = await _broker.RequestAsync(approval, _sessionToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            resolution = null;
        }

        var allow = resolution is { IsValid: true } valid
            && ReferenceEquals(valid.Decision, ApprovalDecision.AllowOnce)
            && valid.State == ApprovalState.Allowed
            && !PermissionKinds.IsAlwaysDenied(kind)
            && !_sessionToken.IsCancellationRequested;

        var outcome = resolution is { IsValid: true } ok ? ok.State : ApprovalState.Cancelled;
        if (!allow && outcome == ApprovalState.Allowed)
        {
            outcome = ApprovalState.Cancelled;
        }

        var published = _publishFactory(seq => new PermissionResolved
        {
            Sequence = seq,
            Timestamp = _time.GetUtcNow(),
            ApprovalId = id,
            Outcome = outcome,
        });

        return allow && published
            ? PermissionDecision.ApproveOnce()
            : PermissionDecision.Reject(RejectFeedback);
    }

    private static string? ToolCallIdOf(PermissionRequest request) => request switch
    {
        PermissionRequestShell r => r.ToolCallId,
        PermissionRequestUrl r => r.ToolCallId,
        PermissionRequestRead r => r.ToolCallId,
        PermissionRequestWrite r => r.ToolCallId,
        PermissionRequestMcp r => r.ToolCallId,
        PermissionRequestCustomTool r => r.ToolCallId,
        PermissionRequestHook r => r.ToolCallId,
        PermissionRequestMemory r => r.ToolCallId,
        PermissionRequestWorkflow r => r.ToolCallId,
        PermissionRequestExtensionEnvAccess r => r.ToolCallId,
        PermissionRequestExtensionManagement r => r.ToolCallId,
        PermissionRequestExtensionPermissionAccess r => r.ToolCallId,
        _ => null,
    };

    /// <summary>
    /// What the card says is being asked. The runtime's own words come first; when it sent none the
    /// card still names the action by kind, so a title is never empty. Unknown kinds say so.
    /// </summary>
    private static string TitleOf(PermissionRequest request, PermissionKind kind)
    {
        var supplied = request switch
        {
            PermissionRequestShell r => r.Intention,
            PermissionRequestUrl r => r.Intention,
            PermissionRequestRead r => r.Intention,
            PermissionRequestWrite r => r.Intention,
            PermissionRequestMcp r => r.ToolTitle,
            PermissionRequestCustomTool r => r.ToolDescription,
            PermissionRequestWorkflow r => r.Description,
            _ => null,
        };

        return string.IsNullOrWhiteSpace(supplied) ? Describe(request, kind) : Bound(supplied);
    }

    private static string Describe(PermissionRequest request, PermissionKind kind) => kind switch
    {
        PermissionKind.Shell => "Run a shell command",
        PermissionKind.Url => "Fetch a URL",
        PermissionKind.Read => "Read a file",
        PermissionKind.Write => "Write a file",
        PermissionKind.Mcp => "Call an MCP tool",
        _ => request switch
        {
            PermissionRequestCustomTool => "Run a custom tool",
            PermissionRequestHook => "Run a hook",
            PermissionRequestMemory => "Store a memory",
            PermissionRequestWorkflow => "Run a workflow",
            PermissionRequestExtensionEnvAccess => "Let an extension read environment variables",
            PermissionRequestExtensionManagement => "Manage an extension",
            PermissionRequestExtensionPermissionAccess => "Let an extension use extra permissions",
            _ => "Unknown request" + (string.IsNullOrWhiteSpace(request.Kind) ? string.Empty : " of kind '" + Bound(request.Kind) + "'"),
        },
    };

    /// <summary>Every field that decides what the user is shown. Over-long ones are rejected, not cut.</summary>
    private static bool ExceedsLimit(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => Over(s.FullCommandText) || s.PossiblePaths.Any(Over) || s.PossibleUrls.Any(u => Over(u.Url)),
        PermissionRequestUrl u => Over(u.Url),
        PermissionRequestRead r => Over(r.Path),
        PermissionRequestWrite w => Over(w.FileName),
        PermissionRequestMcp m => Over(m.ServerName) || Over(m.ToolName),
        PermissionRequestCustomTool c => Over(c.ToolName),
        PermissionRequestHook h => Over(h.ToolName) || Over(h.HookMessage),
        PermissionRequestMemory m => Over(m.Fact),
        PermissionRequestWorkflow w => Over(w.Name) || Over(w.Operation.ToString()),
        PermissionRequestExtensionEnvAccess e => Over(e.ExtensionName) || e.EnvironmentVariables.Any(Over),
        PermissionRequestExtensionManagement e => Over(e.Operation) || Over(e.ExtensionName),
        PermissionRequestExtensionPermissionAccess e => Over(e.ExtensionName) || e.Capabilities.Any(Over),
        _ => false,
    };

    private static bool Over(string? text) => text is not null && text.Length > MaxTextLength;

    /// <summary>
    /// The literal command or target, exactly as the runtime sent it. Null (unknown) when the runtime
    /// sent none; the empty string is "none", never a command.
    /// </summary>
    private static string? TargetOf(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => Supplied(s.FullCommandText),
        PermissionRequestUrl u => Supplied(u.Url),
        PermissionRequestRead r => Supplied(r.Path),
        PermissionRequestWrite w => Supplied(w.FileName),
        PermissionRequestMcp m => Supplied(m.ServerName) is { } server && Supplied(m.ToolName) is { } tool ? server + "/" + tool : Supplied(m.ToolName),
        PermissionRequestCustomTool c => Supplied(c.ToolName),
        PermissionRequestHook h => Supplied(h.ToolName),
        PermissionRequestMemory m => Supplied(m.Fact),
        PermissionRequestWorkflow w => Supplied(w.Name) is { } name && Supplied(w.Operation.ToString()) is { } op ? name + ": " + op : Supplied(w.Name),
        PermissionRequestExtensionEnvAccess e => Supplied(e.ExtensionName) is { } ext ? ext + ": " + string.Join(", ", e.EnvironmentVariables) : null,
        PermissionRequestExtensionManagement e => Supplied(e.Operation),
        PermissionRequestExtensionPermissionAccess e => Supplied(e.ExtensionName) is { } ext ? ext + ": " + string.Join(", ", e.Capabilities) : null,
        _ => null,
    };

    private static string? Supplied(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static string[] PathsOf(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => s.PossiblePaths.Select(Bound).ToArray(),
        PermissionRequestRead r => [Bound(r.Path)],
        PermissionRequestWrite w => [Bound(w.FileName)],
        _ => [],
    };

    private static string[] UrlsOf(PermissionRequest request) => request switch
    {
        PermissionRequestUrl u => [Bound(u.Url)],
        PermissionRequestShell s => s.PossibleUrls.Select(u => Bound(u.Url)).ToArray(),
        _ => [],
    };

    /// <summary>Display-only text (titles). Never used for the command, URL or paths: those are rejected when over the limit, not cut.</summary>
    private static string Bound(string? text) =>
        text is null ? string.Empty : text.Length > MaxTextLength ? text[..MaxTextLength] : text;
}

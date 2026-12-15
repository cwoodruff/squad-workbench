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
        PermissionRequestShell s => s.ToolCallId,
        PermissionRequestUrl u => u.ToolCallId,
        PermissionRequestRead r => r.ToolCallId,
        PermissionRequestWrite w => w.ToolCallId,
        PermissionRequestMcp m => m.ToolCallId,
        _ => null,
    };

    private static string TitleOf(PermissionRequest request, PermissionKind kind) => request switch
    {
        PermissionRequestShell s => Bound(s.Intention),
        PermissionRequestUrl u => Bound(u.Intention),
        PermissionRequestRead r => Bound(r.Intention),
        PermissionRequestWrite w => Bound(w.Intention),
        PermissionRequestMcp m => Bound(m.ToolTitle),
        _ => kind.ToString(),
    };

    private static bool ExceedsLimit(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => Over(s.FullCommandText) || s.PossiblePaths.Any(Over) || s.PossibleUrls.Any(u => Over(u.Url)),
        PermissionRequestUrl u => Over(u.Url),
        PermissionRequestRead r => Over(r.Path),
        PermissionRequestWrite w => Over(w.FileName),
        PermissionRequestMcp m => Over(m.ServerName) || Over(m.ToolName),
        _ => false,
    };

    private static bool Over(string? text) => text is not null && text.Length > MaxTextLength;

    private static string? TargetOf(PermissionRequest request) => request switch
    {
        PermissionRequestShell s => Bound(s.FullCommandText),
        PermissionRequestUrl u => Bound(u.Url),
        PermissionRequestRead r => Bound(r.Path),
        PermissionRequestWrite w => Bound(w.FileName),
        PermissionRequestMcp m => Bound(m.ServerName + "/" + m.ToolName),
        _ => null,
    };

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

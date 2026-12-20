using System.Globalization;
using System.Text.Json;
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
    private readonly Task<bool>? _claimed;

    // claimed completes with true once the session's runtime process is claimed (S5), false when the
    // claim failed. A request that arrives earlier is held, never put to the broker, and rejected when
    // the claim fails: nobody can approve what Stop could not end. Null: no claim is needed.
    public CopilotPermissionHandler(
        string sessionId,
        IApprovalBroker broker,
        Func<Func<long, RuntimeEvent>, bool> publish,
        TimeProvider time,
        CancellationToken sessionToken,
        Task<bool>? claimed = null)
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
        _claimed = claimed;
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

        if (_claimed is not null && !await _claimed.WaitAsync(_sessionToken).ConfigureAwait(false))
        {
            return PermissionDecision.Reject(RejectFeedback);
        }

        // The user must approve the whole action: a field that decides what runs is never cut.
        // An over-long one is rejected without asking (SEC-01/SEC-02).
        var kind = PermissionKinds.FromWireName(request.Kind);
        var id = ApprovalId.New();
        var toolCallId = ToolCallIdOf(request);
        if (ExceedsLimit(request))
        {
            // The refusal is itself journaled (FR-23, WB-044): an over-long request may be an
            // injection attempt, so the audit trail records kind, tool call id and field lengths,
            // never the content.
            PublishRefusal(request, kind, id, toolCallId, RefusalForLength(request));
            return PermissionDecision.Reject(RejectFeedback);
        }

        // A file edit with neither side says nothing about what it writes: the request is malformed
        // and refused unseen (spec 5.2: "at least one side is present").
        if (request is PermissionRequestWrite { FileEdits: { } edits } && edits.Any(edit => edit is null || (edit.Before is null && edit.After is null)))
        {
            PublishRefusal(request, kind, id, toolCallId, "Refused unseen: a file edit has neither a before nor an after side");
            return PermissionDecision.Reject(RejectFeedback);
        }

        // A side with a JSON null path or content is malformed too (spec 5.2: both are required on every
        // side). The SDK accepts the nulls, so without this a null after content would drop every file
        // edit from the card, and a null path would show a move or creation with no destination (spec 2.11).
        if (request is PermissionRequestWrite { FileEdits: { } sides } && sides.Any(HasNullSideField))
        {
            PublishRefusal(request, kind, id, toolCallId, "Refused unseen: a file edit has a side with no path or no content");
            return PermissionDecision.Reject(RejectFeedback);
        }

        // The payload is shown whole before "Allow once" (spec 2.11). One longer than the ceiling is
        // refused unseen, as an over-long command is; the journal gets its source and length only.
        var payload = PayloadOf(request);
        if (payload is not null && payload.Length > ApprovalPayload.Ceiling)
        {
            PublishRefusal(
                request,
                kind,
                id,
                toolCallId,
                $"Refused unseen: the payload ({SourceName(payload.Source)}) is {payload.Length.ToString("N0", CultureInfo.InvariantCulture)} characters long, more than the {ApprovalPayload.Ceiling.ToString("N0", CultureInfo.InvariantCulture)} allowed");
            return PermissionDecision.Reject(RejectFeedback);
        }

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
            Payload = payload,
            FileEdits = FileEditsOf(request),
            SandboxBypassRequested = request is PermissionRequestWrite { RequestSandboxBypass: true },
            SandboxBypassReason = request is PermissionRequestWrite { RequestSandboxBypass: true } bypass ? Supplied(bypass.RequestSandboxBypassReason) : null,
            ServerDisplayName = request is PermissionRequestMcp mcp ? Supplied(mcp.ServerDisplayName) : null,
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
            && !approval.IsDenyOnly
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
    private static bool ExceedsLimit(PermissionRequest request) => LimitedFields(request).Any(field => Over(field.Value));

    /// <summary>The fields subject to the limit, named for the journal. Names are fixed text, never request content.</summary>
    private static IEnumerable<(string Name, string? Value)> LimitedFields(PermissionRequest request)
    {
        static IEnumerable<(string, string?)> List(string name, IEnumerable<string?> values) =>
            values.Select((value, index) => ($"{name}[{index}]", value));

        return request switch
        {
            PermissionRequestShell s => [("command", s.FullCommandText), .. List("path", s.PossiblePaths), .. List("url", s.PossibleUrls.Select(u => u.Url))],
            PermissionRequestUrl u => [("url", u.Url)],
            PermissionRequestRead r => [("path", r.Path)],
            PermissionRequestWrite w => [("file", w.FileName), .. EditPaths(w)],
            PermissionRequestMcp m => [("server", m.ServerName), ("tool", m.ToolName)],
            PermissionRequestCustomTool c => [("tool", c.ToolName)],
            PermissionRequestHook h => [("tool", h.ToolName), ("message", h.HookMessage)],
            PermissionRequestMemory m => [("fact", m.Fact)],
            PermissionRequestWorkflow w => [("name", w.Name), ("operation", w.Operation.ToString())],
            PermissionRequestExtensionEnvAccess e => [("extension", e.ExtensionName), .. List("variable", e.EnvironmentVariables)],
            PermissionRequestExtensionManagement e => [("operation", e.Operation), ("extension", e.ExtensionName)],
            PermissionRequestExtensionPermissionAccess e => [("extension", e.ExtensionName), .. List("capability", e.Capabilities)],
            _ => [],
        };
    }

    /// <summary>The paths of every file edit, before and after, named for the journal.</summary>
    private static IEnumerable<(string Name, string? Value)> EditPaths(PermissionRequestWrite request) =>
        (request.FileEdits ?? []).SelectMany((edit, index) => new (string, string?)[]
        {
            ($"edit[{index}].before", edit?.Before?.Path),
            ($"edit[{index}].after", edit?.After?.Path),
        });

    /// <summary>True when a present side of the edit has a null path or a null content.</summary>
    private static bool HasNullSideField(PermissionWriteFileEdit? edit) =>
        edit is { Before: { Path: null } or { Content: null } }
        || edit is { After: { Path: null } or { Content: null } };

    private static string RefusalForLength(PermissionRequest request)
    {
        var lengths = string.Join(", ", LimitedFields(request).Select(field => $"{field.Name}={field.Value?.Length ?? 0}"));
        return $"Refused unseen: a field is longer than {MaxTextLength} characters (field lengths: {lengths})";
    }

    private void PublishRefusal(PermissionRequest request, PermissionKind kind, ApprovalId id, string? toolCallId, string reason)
    {
        var refused = new ApprovalRequest
        {
            Id = id,
            SessionId = _sessionId,
            ToolCallId = toolCallId,
            Kind = kind,
            RuntimeKind = Bound(request.Kind),
            Title = reason,
            CommandOrTarget = null,
            RefusedUnseen = true,
            RequestedAt = _time.GetUtcNow(),
        };

        if (_publishFactory(seq => new PermissionRequested
        {
            Sequence = seq,
            Timestamp = _time.GetUtcNow(),
            ApprovalId = id,
            ToolCallId = toolCallId,
            Kind = kind,
            Request = refused,
        }))
        {
            _ = _publishFactory(seq => new PermissionResolved
            {
                Sequence = seq,
                Timestamp = _time.GetUtcNow(),
                ApprovalId = id,
                Outcome = ApprovalState.Denied,
            });
        }
    }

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

    /// <summary>
    /// The payload of a <c>write</c> or <c>mcp</c> request (spec 2.11), or null when the runtime sent
    /// none. <c>write</c>: the diff when non-empty (an empty diff counts as not sent), else the new file
    /// contents when sent (empty is an empty file), else the file edits when sent. <c>mcp</c>: the
    /// arguments as the raw JSON text the runtime sent, never rebuilt.
    /// </summary>
    private static ApprovalPayload? PayloadOf(PermissionRequest request)
    {
        switch (request)
        {
            case PermissionRequestWrite write when !string.IsNullOrEmpty(write.Diff):
                return new ApprovalPayload { Source = ApprovalPayloadSource.Diff, Parts = [new ApprovalPayloadPart(write.Diff)] };
            case PermissionRequestWrite write when write.NewFileContents is not null:
                return new ApprovalPayload { Source = ApprovalPayloadSource.NewFileContents, Parts = [new ApprovalPayloadPart(write.NewFileContents)] };
            case PermissionRequestWrite write when FileEditsOf(write) is { Count: > 0 } edits:
                return new ApprovalPayload
                {
                    Source = ApprovalPayloadSource.FileEdits,
                    Parts = [.. edits.Select(edit => new ApprovalPayloadPart(edit.AfterContent, edit))],
                };
            case PermissionRequestMcp mcp when ArgumentsText(mcp) is { } arguments:
                return new ApprovalPayload { Source = ApprovalPayloadSource.McpArguments, Parts = [new ApprovalPayloadPart(arguments)] };
            default:
                return null;
        }
    }

    /// <summary>The MCP arguments as the JSON text the runtime sent, or null when it sent none.</summary>
    private static string? ArgumentsText(PermissionRequestMcp request) => request.Args switch
    {
        null => null,
        JsonElement { ValueKind: JsonValueKind.Undefined or JsonValueKind.Null } => null,
        JsonElement element => element.GetRawText(),
    };

    /// <summary>
    /// Every file edit of a <c>write</c> request, with what it does. The handler refuses a side with a
    /// null path or content before this runs; should one get here anyway, an after side with no content
    /// is not "an empty file", and no file edit is returned (so no file-edits payload, and deny-only
    /// unless another source is sent).
    /// </summary>
    private static IReadOnlyList<ApprovalFileEdit> FileEditsOf(PermissionRequest request)
    {
        if (request is not PermissionRequestWrite { FileEdits: { } edits } || edits.Any(edit => edit?.After is { Content: null }))
        {
            return [];
        }

        return [.. edits.Where(edit => edit is not null && (edit.Before is not null || edit.After is not null)).Select(edit => new ApprovalFileEdit(
            edit.Before is null ? ApprovalFileEditKind.Creation
                : edit.After is null ? ApprovalFileEditKind.Deletion
                : string.Equals(edit.Before.Path, edit.After.Path, StringComparison.Ordinal) ? ApprovalFileEditKind.Change
                : ApprovalFileEditKind.Move,
            edit.Before?.Path,
            edit.After?.Path,
            edit.After?.Content))];
    }

    private static string SourceName(ApprovalPayloadSource source) => source switch
    {
        ApprovalPayloadSource.Diff => "diff",
        ApprovalPayloadSource.NewFileContents => "new file contents",
        ApprovalPayloadSource.FileEdits => "file edits",
        ApprovalPayloadSource.McpArguments => "MCP arguments",
        _ => "unknown",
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

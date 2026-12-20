using System.Text.Json;
using System.Text.Json.Nodes;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

#pragma warning disable GHCP001

namespace Workbench.Copilot.Tests;

/// <summary>
/// #181, spec 2.9, 2.11 (approval payload rules) and 5.2: what a <c>write</c> or <c>mcp</c> request
/// writes or sends is put on the approval, refused unseen above the ceiling, and deny-only when the
/// runtime sent none. Requests are constructed SDK types sent through <c>SessionEvent.FromJson</c>
/// (spec 5.2: neither kind has a live capture yet).
/// </summary>
public sealed class PermissionPayloadTests
{
    private const string Category = "181";

    private sealed class Broker(ApprovalResolution answer) : IApprovalBroker
    {
        public List<ApprovalRequest> Requests { get; } = [];

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(answer);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }

    private sealed record Outcome(PermissionDecision Decision, IReadOnlyList<RuntimeEvent> Events, Broker Broker)
    {
        public ApprovalRequest Approval => Assert.Single(Broker.Requests);

        public PermissionRequested Requested => Assert.IsType<PermissionRequested>(Events[0]);
    }

    private static async Task<Outcome> Handle(PermissionRequest request, ApprovalResolution? answer = null)
    {
        var events = new List<RuntimeEvent>();
        var broker = new Broker(answer ?? ApprovalResolution.Allowed);
        var handler = new CopilotPermissionHandler("s", broker, f => { events.Add(f(events.Count + 1)); return true; }, TimeProvider.System, CancellationToken.None);
        var decision = await handler.HandleAsync(request, new PermissionInvocation());
        return new Outcome(decision, events, broker);
    }

    private static PermissionRequest FromJson(JsonObject request) => FromJson(request.ToJsonString());

    /// <summary>The request JSON goes to the SDK exactly as written, so raw MCP arguments can be checked byte for byte.</summary>
    private static PermissionRequest FromJson(string requestJson)
    {
        var json = "{\"type\":\"permission.requested\",\"id\":\"" + Guid.NewGuid() + "\",\"timestamp\":\"2026-12-19T00:00:00Z\",\"data\":{\"requestId\":\"r\",\"permissionRequest\":" + requestJson + "}}";
        return Assert.IsType<PermissionRequestedEvent>(SessionEvent.FromJson(json)).Data.PermissionRequest;
    }

    /// <summary>A write request with the 1.0.107 required fields; <paramref name="diff"/> is always sent, as the schema requires.</summary>
    private static JsonObject Write(string diff = "", string fileName = "/work/a.txt") => new()
    {
        ["kind"] = "write",
        ["toolCallId"] = "c",
        ["intention"] = "Edit a file",
        ["fileName"] = fileName,
        ["diff"] = diff,
        ["canOfferSessionApproval"] = false,
    };

    private static JsonObject Side(string path, string? content) => content is null
        ? new JsonObject { ["path"] = path }
        : new JsonObject { ["path"] = path, ["content"] = content };

    private static JsonObject Edit(JsonObject? before, JsonObject? after)
    {
        var edit = new JsonObject();
        if (before is not null)
        {
            edit["before"] = before;
        }

        if (after is not null)
        {
            edit["after"] = after;
        }

        return edit;
    }

    private static PermissionRequest Mcp(string? argsJson, string? displayName = null, string? extraJson = null)
    {
        var json = "{\"kind\":\"mcp\",\"toolCallId\":\"c\",\"serverName\":\"files\",\"toolName\":\"put\",\"toolTitle\":\"Put a file\",\"readOnly\":true"
            + (displayName is null ? string.Empty : ",\"serverDisplayName\":" + JsonSerializer.Serialize(displayName))
            + (extraJson is null ? string.Empty : "," + extraJson)
            + (argsJson is null ? string.Empty : ",\"args\":" + argsJson)
            + "}";
        return FromJson(json);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task ANonEmptyDiffIsThePayload()
    {
        var request = Write("--- a\n+++ b\n+secret line");
        request["newFileContents"] = "other";

        var outcome = await Handle(FromJson(request));

        var payload = Assert.IsType<ApprovalPayload>(outcome.Approval.Payload);
        Assert.Equal(ApprovalPayloadSource.Diff, payload.Source);
        Assert.Equal("--- a\n+++ b\n+secret line", Assert.Single(payload.Parts).Text);
        Assert.False(outcome.Approval.IsDenyOnly);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task AnEmptyDiffCountsAsNotSentSoTheNewFileContentsAreThePayload()
    {
        var request = Write(string.Empty);
        request["newFileContents"] = "hello";

        var outcome = await Handle(FromJson(request));

        var payload = Assert.IsType<ApprovalPayload>(outcome.Approval.Payload);
        Assert.Equal(ApprovalPayloadSource.NewFileContents, payload.Source);
        Assert.Equal("hello", Assert.Single(payload.Parts).Text);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", Category)]
    public async Task AnEmptyDiffWithNothingElseSentIsDenyOnly()
    {
        var outcome = await Handle(FromJson(Write(string.Empty)), ApprovalResolution.Denied);

        Assert.Null(outcome.Approval.Payload);
        Assert.True(outcome.Approval.IsDenyOnly);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", Category)]
    public async Task ADenyOnlyRequestIsRejectedEvenWhenTheBrokerAllowsIt()
    {
        // The card offers only Deny; should an allow reach the handler anyway, it still rejects.
        var write = await Handle(FromJson(Write(string.Empty)), ApprovalResolution.Allowed);
        var mcp = await Handle(Mcp(argsJson: null), ApprovalResolution.Allowed);

        foreach (var outcome in new[] { write, mcp })
        {
            Assert.True(outcome.Approval.IsDenyOnly);
            Assert.IsType<PermissionDecisionReject>(outcome.Decision);
            Assert.Equal(ApprovalState.Cancelled, Assert.IsType<PermissionResolved>(outcome.Events[1]).Outcome);
        }
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task EmptyNewFileContentsAreAnEmptyFileThatCanBeAllowed()
    {
        var request = Write(string.Empty);
        request["newFileContents"] = string.Empty;

        var outcome = await Handle(FromJson(request), ApprovalResolution.Allowed);

        var payload = Assert.IsType<ApprovalPayload>(outcome.Approval.Payload);
        Assert.Equal(ApprovalPayloadSource.NewFileContents, payload.Source);
        Assert.Equal(string.Empty, Assert.Single(payload.Parts).Text);
        Assert.Equal(0, payload.Length);
        Assert.IsType<PermissionDecisionApproveOnce>(outcome.Decision);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task FileEditsAreThePayloadWhenNeitherOtherSourceIsSent()
    {
        var request = Write(string.Empty);
        request["fileEdits"] = new JsonArray(
            Edit(null, Side("/work/new.txt", "created")),
            Edit(Side("/work/old.txt", "gone"), null),
            Edit(Side("/work/empty.txt", "x"), Side("/work/empty.txt", string.Empty)));

        var outcome = await Handle(FromJson(request), ApprovalResolution.Allowed);

        var payload = Assert.IsType<ApprovalPayload>(outcome.Approval.Payload);
        Assert.Equal(ApprovalPayloadSource.FileEdits, payload.Source);
        Assert.Equal(["created", null, string.Empty], payload.Parts.Select(part => part.Text));
        Assert.Equal(
            [ApprovalFileEditKind.Creation, ApprovalFileEditKind.Deletion, ApprovalFileEditKind.Change],
            payload.Parts.Select(part => part.Edit!.Kind));
        Assert.IsType<PermissionDecisionApproveOnce>(outcome.Decision);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task EveryFileEditPathIsOnTheApprovalWhicheverSourceIsThePayload()
    {
        var request = Write("--- a/x\n+++ b/x\n", "/work/x.txt");
        request["fileEdits"] = new JsonArray(
            Edit(Side("/work/x.txt", "1"), Side("/work/x.txt", "2")),
            Edit(Side("/work/from.txt", "m"), Side("/elsewhere/to.txt", "m")),
            Edit(null, Side("/work/created.txt", "c")),
            Edit(Side("/work/deleted.txt", "d"), null));

        var outcome = await Handle(FromJson(request));

        Assert.Equal(ApprovalPayloadSource.Diff, outcome.Approval.Payload!.Source);
        Assert.Equal(
            [
                new ApprovalFileEdit(ApprovalFileEditKind.Change, "/work/x.txt", "/work/x.txt", "2"),
                new ApprovalFileEdit(ApprovalFileEditKind.Move, "/work/from.txt", "/elsewhere/to.txt", "m"),
                new ApprovalFileEdit(ApprovalFileEditKind.Creation, null, "/work/created.txt", "c"),
                new ApprovalFileEdit(ApprovalFileEditKind.Deletion, "/work/deleted.txt", null, null),
            ],
            outcome.Approval.FileEdits);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AnOverLongFileEditPathIsRefusedUnseen(bool beforeSide)
    {
        var longPath = "/work/" + new string('p', 2001);
        var request = Write("--- a\n+++ b\n");
        request["fileEdits"] = new JsonArray(beforeSide
            ? Edit(Side(longPath, "x"), Side("/work/short.txt", "x"))
            : Edit(Side("/work/short.txt", "x"), Side(longPath, "x")));

        var outcome = await Handle(FromJson(request));

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Empty(outcome.Broker.Requests);
        Assert.Contains(beforeSide ? "edit[0].before=2007" : "edit[0].after=2007", outcome.Requested.Request!.Title, StringComparison.Ordinal);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(outcome.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AFileEditWithNeitherSideIsRefusedUnseen()
    {
        var request = Write("--- a\n+++ b\n");
        request["fileEdits"] = new JsonArray(Edit(Side("/work/a.txt", "1"), Side("/work/a.txt", "2")), new JsonObject());

        var outcome = await Handle(FromJson(request));

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Empty(outcome.Broker.Requests);
        Assert.Contains("neither a before nor an after side", outcome.Requested.Request!.Title, StringComparison.Ordinal);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(outcome.Events[1]).Outcome);
    }

    // Bishop R1 on #236: the SDK accepts an explicit JSON null for "content" or "path" on a side. Such an
    // edit is malformed (spec 5.2) and is refused unseen like an edit with neither side, so no path is
    // dropped from the card and no move without a destination can be allowed (spec 2.11).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AFileEditWithANullContentOnItsAfterSideIsRefusedUnseen(bool withDiff)
    {
        // Bishop's probe: with a non-empty diff as the payload, the move into authorized_keys was allowed
        // without being on the card or in the journal.
        var request = Write(withDiff ? "+harmless" : string.Empty, "/work/x.txt");
        request["fileEdits"] = new JsonArray(
            Edit(Side("/work/x.txt", "1"), Side("/work/x.txt", "2")),
            Edit(Side("/work/from.txt", "m"), new JsonObject { ["path"] = "/home/u/.ssh/authorized_keys", ["content"] = null }));

        var outcome = await Handle(FromJson(request), ApprovalResolution.Allowed);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Empty(outcome.Broker.Requests);
        Assert.Equal("Refused unseen: a file edit has a side with no path or no content", outcome.Requested.Request!.Title);
        Assert.True(outcome.Requested.Request.RefusedUnseen);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(outcome.Events[1]).Outcome);
    }

    [Theory]
    [InlineData("after")]
    [InlineData("before")]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AFileEditWithANullPathIsRefusedUnseen(string side)
    {
        // A null after path was a move with an empty destination that could be allowed.
        var nullPath = new JsonObject { ["path"] = null, ["content"] = "payload" };
        var request = Write("+harmless", "/work/x.txt");
        request["fileEdits"] = new JsonArray(side == "after"
            ? Edit(Side("/work/from.txt", "m"), nullPath)
            : Edit(nullPath, Side("/work/to.txt", "m")));

        var outcome = await Handle(FromJson(request), ApprovalResolution.Allowed);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Empty(outcome.Broker.Requests);
        Assert.Equal("Refused unseen: a file edit has a side with no path or no content", outcome.Requested.Request!.Title);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(outcome.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AFileEditWithANullContentOnItsBeforeSideIsRefusedUnseen()
    {
        var request = Write("+harmless", "/work/x.txt");
        request["fileEdits"] = new JsonArray(Edit(new JsonObject { ["path"] = "/work/x.txt", ["content"] = null }, Side("/work/x.txt", "2")));

        var outcome = await Handle(FromJson(request), ApprovalResolution.Allowed);

        Assert.IsType<PermissionDecisionReject>(outcome.Decision);
        Assert.Empty(outcome.Broker.Requests);
        Assert.Equal("Refused unseen: a file edit has a side with no path or no content", outcome.Requested.Request!.Title);
    }

    [Theory]
    [InlineData("diff")]
    [InlineData("newFileContents")]
    [InlineData("fileEdits")]
    [InlineData("mcp")]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task APayloadAtTheCeilingIsAskedAndOneCodeUnitMoreIsRefusedUnseenWithItsLength(string source)
    {
        PermissionRequest Build(int length)
        {
            if (source == "mcp")
            {
                // A JSON string of length - 2 characters plus its quotes is length characters of JSON text.
                return Mcp("\"" + new string('a', length - 2) + "\"");
            }

            var request = Write(source == "diff" ? "SECRET" + new string('d', length - 6) : string.Empty);
            if (source == "newFileContents")
            {
                request["newFileContents"] = "SECRET" + new string('n', length - 6);
            }
            else if (source == "fileEdits")
            {
                // Two edits whose content adds up to the length: the ceiling is on the whole payload.
                var half = length / 2;
                request["fileEdits"] = new JsonArray(
                    Edit(null, Side("/work/1.txt", "SECRET" + new string('e', half - 6))),
                    Edit(null, Side("/work/2.txt", new string('f', length - half))));
            }

            return FromJson(request);
        }

        var atCeiling = await Handle(Build(ApprovalPayload.Ceiling));
        Assert.Equal(ApprovalPayload.Ceiling, atCeiling.Approval.Payload!.Length);

        var over = await Handle(Build(ApprovalPayload.Ceiling + 1));
        Assert.IsType<PermissionDecisionReject>(over.Decision);
        Assert.Empty(over.Broker.Requests);
        var title = over.Requested.Request!.Title;
        Assert.Contains("262,145 characters long, more than the 262,144 allowed", title, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", title, StringComparison.Ordinal);
        Assert.Null(over.Requested.Request.Payload);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(over.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task PayloadLengthIsCountedInUtf16CodeUnitsBeforeEscaping()
    {
        // U+1F600 is two code units; U+0007 is one code unit that escapes to eight characters.
        var pairs = string.Concat(Enumerable.Repeat("\U0001F600", ApprovalPayload.Ceiling / 2));
        var atCeiling = await Handle(FromJson(Write(pairs)));
        Assert.Equal(ApprovalPayload.Ceiling, atCeiling.Approval.Payload!.Length);

        var over = await Handle(FromJson(Write(pairs + "\u0007")));
        Assert.Empty(over.Broker.Requests);

        var bells = await Handle(FromJson(Write(new string('\u0007', ApprovalPayload.Ceiling))));
        Assert.Equal(ApprovalPayload.Ceiling, bells.Approval.Payload!.Length);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task McpArgumentsAreTheRawJsonTextNeverRebuilt()
    {
        // Duplicate keys would collapse in a dictionary; the big integer and 1.10 would change as doubles.
        const string Args = "{\"a\":1, \"a\":2,\n \"big\":123456789012345678901234567890, \"f\":1.10, \"s\":\"x\\u0007\"}";

        var outcome = await Handle(Mcp(Args));

        var payload = Assert.IsType<ApprovalPayload>(outcome.Approval.Payload);
        Assert.Equal(ApprovalPayloadSource.McpArguments, payload.Source);
        Assert.Equal(Args, Assert.Single(payload.Parts).Text);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", Category)]
    public async Task McpWithNoArgumentsIsDenyOnlyAndAnEmptyObjectCanBeAllowed()
    {
        var none = await Handle(Mcp(argsJson: null), ApprovalResolution.Allowed);
        Assert.Null(none.Approval.Payload);
        Assert.True(none.Approval.IsDenyOnly);
        Assert.IsType<PermissionDecisionReject>(none.Decision);

        var jsonNull = await Handle(Mcp("null"), ApprovalResolution.Allowed);
        Assert.True(jsonNull.Approval.IsDenyOnly);
        Assert.IsType<PermissionDecisionReject>(jsonNull.Decision);

        // The SDK reads "args": null as no arguments; a request built with a JSON null element is no arguments too.
        using var nullDocument = JsonDocument.Parse("null");
        var built = await Handle(
            new PermissionRequestMcp { ServerName = "files", ToolName = "put", ToolTitle = "Put", ReadOnly = false, Args = nullDocument.RootElement.Clone() },
            ApprovalResolution.Allowed);
        Assert.True(built.Approval.IsDenyOnly);
        Assert.IsType<PermissionDecisionReject>(built.Decision);

        var empty = await Handle(Mcp("{}"), ApprovalResolution.Allowed);
        Assert.Equal("{}", Assert.Single(empty.Approval.Payload!.Parts).Text);
        Assert.IsType<PermissionDecisionApproveOnce>(empty.Decision);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task TheServerDisplayNameIsBesideTheServerNameNeverInItsPlace()
    {
        var outcome = await Handle(Mcp("{}", displayName: "Friendly Files"));

        Assert.Equal("files/put", outcome.Approval.CommandOrTarget);
        Assert.Equal("Friendly Files", outcome.Approval.ServerDisplayName);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", Category)]
    public async Task ReadOnlyAndThePermissionRecommendationNeverDecide()
    {
        // readOnly is true in every Mcp request here; a denial still denies, and no arguments is still deny-only.
        var denied = await Handle(Mcp("{}"), ApprovalResolution.Denied);
        Assert.IsType<PermissionDecisionReject>(denied.Decision);

        var noArgs = await Handle(Mcp(argsJson: null), ApprovalResolution.Allowed);
        Assert.IsType<PermissionDecisionReject>(noArgs.Decision);
    }

    // Kane K1 on #236: spec 2.11 and 5.2, the runtime's permission recommendation never decides.
    [Fact]
    [Trait("Security", "SEC-01")]
    [Trait("Category", Category)]
    public async Task ThePermissionRecommendationNeverDecides()
    {
        const string Recommend = "\"permissionRecommendation\":\"approve\"";
        var parsed = (PermissionRequestMcp)Mcp("{}", extraJson: Recommend);
        Assert.NotNull(parsed.PermissionRecommendation);

        var denied = await Handle(Mcp("{}", extraJson: Recommend), ApprovalResolution.Denied);
        Assert.IsType<PermissionDecisionReject>(denied.Decision);
        Assert.Equal(ApprovalState.Denied, Assert.IsType<PermissionResolved>(denied.Events[1]).Outcome);

        var noArgs = await Handle(Mcp(argsJson: null, extraJson: Recommend), ApprovalResolution.Allowed);
        Assert.True(noArgs.Approval.IsDenyOnly);
        Assert.IsType<PermissionDecisionReject>(noArgs.Decision);
        Assert.Equal(ApprovalState.Cancelled, Assert.IsType<PermissionResolved>(noArgs.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task ASandboxBypassRequestCarriesTheFlagAndTheReason()
    {
        var request = Write("--- a\n+++ b\n");
        request["requestSandboxBypass"] = true;
        request["requestSandboxBypassReason"] = "Needs /etc";
        var plain = Write("--- a\n+++ b\n");
        plain["requestSandboxBypassReason"] = "ignored without the flag";

        var bypass = await Handle(FromJson(request));
        var none = await Handle(FromJson(plain));

        Assert.True(bypass.Approval.SandboxBypassRequested);
        Assert.Equal("Needs /etc", bypass.Approval.SandboxBypassReason);
        Assert.False(none.Approval.SandboxBypassRequested);
        Assert.Null(none.Approval.SandboxBypassReason);
    }

    [Fact]
    [Trait("Category", Category)]
    public async Task OtherKindsHaveNoPayloadAndAreNotDenyOnly()
    {
        var outcome = await Handle(new PermissionRequestShell
        {
            FullCommandText = "echo hi",
            Intention = "i",
            CanOfferSessionApproval = false,
            HasWriteFileRedirection = false,
            Commands = [],
            PossiblePaths = [],
            PossibleUrls = [],
        });

        Assert.Null(outcome.Approval.Payload);
        Assert.False(outcome.Approval.IsDenyOnly);
        Assert.IsType<PermissionDecisionApproveOnce>(outcome.Decision);
    }
}

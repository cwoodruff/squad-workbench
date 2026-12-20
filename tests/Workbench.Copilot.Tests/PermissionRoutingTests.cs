using System.Text.Json.Nodes;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

// GHCP001: PermissionDecision is the SDK's own, experimental decision type.
#pragma warning disable GHCP001

namespace Workbench.Copilot.Tests;

/// <summary>
/// WB-036: every kind of SDK 1.0.29 permission request, and the recorded requests of Spike A and
/// Spike B, go through the adapter's production handler into the real approval broker.
/// </summary>
public sealed class PermissionRoutingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] KnownKinds =
    [
        "shell", "url", "read", "write", "mcp", "custom-tool", "hook", "memory", "workflow",
        "extension-env-access", "extension-management", "extension-permission-access",
    ];

    public static TheoryData<string> Kinds => [.. KnownKinds];

    /// <summary>The smallest JSON the SDK accepts for each kind: its required properties, with placeholder values.</summary>
    private static string Minimal(string kind) => kind switch
    {
        "shell" => """{"kind":"shell","toolCallId":"call-1","fullCommandText":"echo hi","intention":"run","canOfferSessionApproval":false,"hasWriteFileRedirection":false,"commands":[],"possiblePaths":[],"possibleUrls":[]}""",
        "url" => """{"kind":"url","toolCallId":"call-1","intention":"fetch","url":"https://example.com/"}""",
        "read" => """{"kind":"read","toolCallId":"call-1","intention":"read","path":"a.txt"}""",
        // write and mcp carry a payload: without one they are deny-only (#181, spec 2.11).
        "write" => """{"kind":"write","toolCallId":"call-1","intention":"write","fileName":"a.txt","diff":"+a","canOfferSessionApproval":false}""",
        "mcp" => """{"kind":"mcp","toolCallId":"call-1","serverName":"s","toolName":"t","toolTitle":"T","readOnly":false,"args":{}}""",
        "custom-tool" => """{"kind":"custom-tool","toolCallId":"call-1","toolName":"t","toolDescription":"d"}""",
        "hook" => """{"kind":"hook","toolCallId":"call-1","toolName":"t"}""",
        "memory" => """{"kind":"memory","toolCallId":"call-1","fact":"f"}""",
        "workflow" => """{"kind":"workflow","toolCallId":"call-1","name":"n","description":"d","operation":"o","approvalKey":"k","phases":[],"canPersistApproval":false}""",
        "extension-env-access" => """{"kind":"extension-env-access","toolCallId":"call-1","extensionName":"e","environmentVariables":["A"]}""",
        "extension-management" => """{"kind":"extension-management","toolCallId":"call-1","operation":"install"}""",
        "extension-permission-access" => """{"kind":"extension-permission-access","toolCallId":"call-1","extensionName":"e","capabilities":["c"]}""",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The SDK's own JSON contract: a request is the <c>permissionRequest</c> of a <c>permission.requested</c> event.</summary>
    private static PermissionRequest FromJson(string requestJson)
    {
        var json = "{\"type\":\"permission.requested\",\"id\":\"" + Guid.NewGuid() + "\",\"timestamp\":\"2026-12-14T00:00:00Z\",\"data\":{\"requestId\":\"r1\",\"permissionRequest\":" + requestJson + "}}";
        return Assert.IsType<PermissionRequestedEvent>(SessionEvent.FromJson(json)).Data.PermissionRequest;
    }

    private static string FixtureRequestJson(string path)
    {
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", path)))!;
        var request = file["request"]!.AsObject();

        // The capture left the discriminator out of "request"; the file records it beside it.
        request["kind"] = file["kind"]!.DeepClone();
        return request.ToJsonString();
    }

    private sealed class Recorder
    {
        private long _sequence;

        public List<RuntimeEvent> Events { get; } = [];

        public bool Publish(Func<long, RuntimeEvent> create)
        {
            lock (Events)
            {
                Events.Add(create(++_sequence));
                return true;
            }
        }
    }

    private sealed class RecordingBroker(IApprovalBroker inner) : IApprovalBroker
    {
        public List<ApprovalRequest> Requests { get; } = [];

        public IReadOnlyList<ApprovalRequest> Pending => inner.Pending;

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            return inner.RequestAsync(request, ct);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => inner.Decide(id, decision);
    }

    private static CopilotPermissionHandler Handler(IApprovalBroker broker, Recorder recorder) =>
        new("root-session", broker, recorder.Publish, TimeProvider.System, CancellationToken.None);

    private static async Task<ApprovalRequest> WaitForRequestAsync(RecordingBroker broker, int count)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            lock (broker.Requests)
            {
                if (broker.Requests.Count >= count)
                {
                    return broker.Requests[count - 1];
                }
            }

            await Task.Delay(10, timeout.Token);
        }
    }

    /// <summary>Each of the twelve SDK kinds reaches the broker as its own kind, never as unknown, and is allowed only by the broker's allow-once.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task EachKnownKindIsMappedAndOnlyABrokerAllowOnceAllowsIt(string kind)
    {
        var request = FromJson(Minimal(kind));
        Assert.NotEqual(typeof(PermissionRequest), request.GetType());
        Assert.Equal(kind, request.Kind);

        foreach (var allow in new[] { true, false })
        {
            var broker = new RecordingBroker(new ApprovalBroker());
            var recorder = new Recorder();
            var decision = Handler(broker, recorder).HandleAsync(request, new PermissionInvocation());

            var held = await WaitForRequestAsync(broker, 1);
            Assert.Equal(PermissionKinds.FromWireName(kind), held.Kind);
            Assert.NotEqual(PermissionKind.Unknown, held.Kind);
            Assert.Equal(kind, held.RuntimeKind);
            Assert.Equal("root-session", held.SessionId);
            Assert.False(decision.IsCompleted);

            broker.Decide(held.Id, allow ? ApprovalDecision.AllowOnce : ApprovalDecision.Deny);

            Assert.IsType(allow ? typeof(PermissionDecisionApproveOnce) : typeof(PermissionDecisionReject), await decision);
        }
    }

    /// <summary>
    /// SDK 1.0.29 does NOT fall back to the base type for a kind it does not define: it throws while
    /// deserialising the event, so the request never reaches the adapter's handler. This pins that
    /// behaviour: if an upgrade starts delivering such requests, the test below the next one must
    /// still hold and this one fails so the adapter is looked at again.
    /// </summary>
    [Theory]
    [InlineData("""{"kind":"teleport","toolCallId":"c1"}""")]
    [InlineData("""{"kind":"SHELL"}""")]
    [InlineData("""{"kind":""}""")]
    public void TheSdkRejectsAKindItDoesNotDefineBeforeTheAdapterSeesIt(string requestJson) =>
        Assert.ThrowsAny<Exception>(() => FromJson(requestJson));

    /// <summary>A request the adapter cannot classify (the SDK base type) is shown as unknown and denied even when the broker would allow.</summary>
    [Theory]
    [InlineData("something-new")]
    [InlineData("SHELL")]
    [InlineData("")]
    public async Task AnUnrecognisedKindIsUnknownAndDeniedEvenWhenTheBrokerWouldAllow(string kind)
    {
        var request = new PermissionRequest { Kind = kind };
        var allowEverything = new AllowingBroker();
        var recorder = new Recorder();

        var decision = await Handler(allowEverything, recorder).HandleAsync(request, new PermissionInvocation());

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.Equal(PermissionKind.Unknown, Assert.Single(allowEverything.Requests).Kind);
        Assert.NotEqual(ApprovalState.Allowed, recorder.Events.OfType<PermissionResolved>().Single().Outcome);
    }

    /// <summary>The Spike A pair: a <c>url</c> then a <c>shell</c> request sharing one tool call id.</summary>
    [Fact]
    public async Task TheUrlAllowPairIsTwoApprovalsWithDistinctIdsDecidedIndependently()
    {
        var url = FromJson(FixtureRequestJson("spike-a/url-allow.01.url.request.json"));
        var shell = FromJson(FixtureRequestJson("spike-a/url-allow.02.shell.request.json"));
        Assert.IsType<PermissionRequestUrl>(url);
        Assert.IsType<PermissionRequestShell>(shell);

        var broker = new RecordingBroker(new ApprovalBroker());
        var recorder = new Recorder();
        var handler = Handler(broker, recorder);
        var urlDecision = handler.HandleAsync(url, new PermissionInvocation());
        var first = await WaitForRequestAsync(broker, 1);
        var shellDecision = handler.HandleAsync(shell, new PermissionInvocation());
        var second = await WaitForRequestAsync(broker, 2);

        Assert.Equal(PermissionKind.Url, first.Kind);
        Assert.Equal(PermissionKind.Shell, second.Kind);
        Assert.Equal(first.ToolCallId, second.ToolCallId);
        Assert.NotNull(first.ToolCallId);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("curl -sS -o url-fetch.html https://example.com/", second.CommandOrTarget);
        Assert.Equal(2, broker.Pending.Count);

        // Deciding the shell request leaves the url request pending, and the reverse.
        broker.Decide(second.Id, ApprovalDecision.Deny);
        Assert.IsType<PermissionDecisionReject>(await shellDecision);
        Assert.False(urlDecision.IsCompleted);
        Assert.Equal(first.Id, Assert.Single(broker.Pending).Id);

        broker.Decide(first.Id, ApprovalDecision.AllowOnce);
        Assert.IsType<PermissionDecisionApproveOnce>(await urlDecision);

        // No event stream was captured for this pair, so no member can be named.
        var attributor = new MemberAttributor();
        Assert.Equal(ApprovalMember.Unknown, attributor.MemberOf(first.ToolCallId));
        Assert.Equal(ApprovalMember.Unknown, attributor.MemberOf(second.ToolCallId));
    }

    /// <summary>Spike B: two members' shell requests pending under the one root session id, attributed from the recorded event stream.</summary>
    [Fact]
    public async Task TheTwoDispatchTwoRequestsAreDecidedIndependentlyAndAttributedToAshAndDallas()
    {
        var attributor = new MemberAttributor();
        var translator = new CopilotEventTranslator(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        long sequence = 0;
        foreach (var sdkEvent in TranslatorTests.RecordedEvents())
        {
            if (translator.Translate(sdkEvent) is { } runtimeEvent)
            {
                attributor.Observe(runtimeEvent with { Sequence = ++sequence });
            }
        }

        var ash = FromJson(FixtureRequestJson("dispatch-two.permission-01.shell.request.json"));
        var dallas = FromJson(FixtureRequestJson("dispatch-two.permission-02.shell.request.json"));
        var broker = new RecordingBroker(new ApprovalBroker());
        var recorder = new Recorder();
        var handler = Handler(broker, recorder);

        var ashDecision = handler.HandleAsync(ash, new PermissionInvocation());
        var ashRequest = await WaitForRequestAsync(broker, 1);
        var dallasDecision = handler.HandleAsync(dallas, new PermissionInvocation());
        var dallasRequest = await WaitForRequestAsync(broker, 2);

        Assert.Equal(ashRequest.SessionId, dallasRequest.SessionId);
        Assert.NotEqual(ashRequest.Id, dallasRequest.Id);
        Assert.Equal("ash", attributor.MemberOf(ashRequest.ToolCallId).Name, ignoreCase: true);
        Assert.Equal("dallas", attributor.MemberOf(dallasRequest.ToolCallId).Name, ignoreCase: true);
        Assert.All([ashRequest, dallasRequest], request => Assert.Equal(ApprovalMemberKind.Member, attributor.MemberOf(request.ToolCallId).Kind));

        // As captured: Ash's command was approved, Dallas's was rejected; out of order.
        broker.Decide(dallasRequest.Id, ApprovalDecision.Deny);
        Assert.IsType<PermissionDecisionReject>(await dallasDecision);
        Assert.False(ashDecision.IsCompleted);
        broker.Decide(ashRequest.Id, ApprovalDecision.AllowOnce);
        Assert.IsType<PermissionDecisionApproveOnce>(await ashDecision);
        Assert.Empty(broker.Pending);
    }

    [Fact]
    public void AttributionIsUnknownUntilTheOwnerIsSeenThenCoordinatorOrMember()
    {
        var attributor = new MemberAttributor();
        Assert.Equal(ApprovalMember.Unknown, attributor.MemberOf(null));
        Assert.Equal(ApprovalMember.Unknown, attributor.MemberOf("t1"));

        attributor.Observe(new ToolCallStarted { Sequence = 1, Timestamp = default, ToolCallId = "t1", ToolName = "task" });
        Assert.Equal(ApprovalMember.Coordinator, attributor.MemberOf("t1"));

        attributor.Observe(new ToolCallStarted { Sequence = 2, Timestamp = default, ToolCallId = "t2", ToolName = "bash", Member = new RuntimeMember("a1", null) });
        var nameless = attributor.MemberOf("t2");
        Assert.Equal(ApprovalMemberKind.Member, nameless.Kind);
        Assert.False(nameless.IsKnown);

        attributor.Observe(new MemberDispatchStarted
        {
            Sequence = 3,
            Timestamp = default,
            Member = new RuntimeMember("a1", null),
            ToolCallId = "t1",
            Dispatched = new RuntimeMember("general-purpose", "Ash"),
            Description = "d",
        });
        Assert.Equal("Ash", attributor.MemberOf("t2").Name);
        Assert.True(attributor.MemberOf("t2").IsKnown);
        Assert.Equal(ApprovalMemberKind.Coordinator, attributor.MemberOf("t1").Kind);
    }

    private sealed class AllowingBroker : IApprovalBroker
    {
        public List<ApprovalRequest> Requests { get; } = [];

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(ApprovalResolution.Allowed);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }
}

using System.Text.Json.Nodes;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime.Copilot;

#pragma warning disable GHCP001

namespace Workbench.Copilot.Tests;

/// <summary>WB-037: what the approval card is built from, checked against the recorded SDK permission requests.</summary>
public sealed class PermissionPresentationTests
{
    private static async Task<ApprovalRequest> CardFor(PermissionRequest request)
    {
        ApprovalRequest? seen = null;
        var broker = new Capture(r => seen = r);
        var handler = new CopilotPermissionHandler("s", broker, f => { _ = f(1); return true; }, TimeProvider.System, CancellationToken.None);

        _ = await handler.HandleAsync(request, new PermissionInvocation());

        return seen ?? throw new InvalidOperationException("The request never reached the broker.");
    }

    private static PermissionRequest FromFixture(string path)
    {
        var file = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", path)))!;
        var request = file["request"]!.AsObject();
        request["kind"] = file["kind"]!.DeepClone();
        return FromJson(request.ToJsonString());
    }

    private static PermissionRequest FromJson(string requestJson)
    {
        var json = "{\"type\":\"permission.requested\",\"id\":\"" + Guid.NewGuid() + "\",\"timestamp\":\"2026-12-14T00:00:00Z\",\"data\":{\"requestId\":\"r\",\"permissionRequest\":" + requestJson + "}}";
        return Assert.IsType<PermissionRequestedEvent>(SessionEvent.FromJson(json)).Data.PermissionRequest;
    }

    private static PermissionRequestShell Shell(string command) => new()
    {
        FullCommandText = command,
        Intention = "i",
        CanOfferSessionApproval = false,
        HasWriteFileRedirection = false,
        Commands = [],
        PossiblePaths = [],
        PossibleUrls = [],
    };

    [Fact]
    public async Task ExecuteFixtureShowsTheCommandPathsAndUrlsAsRecorded()
    {
        var card = await CardFor(FromFixture("spike-a/url-allow.02.shell.request.json"));

        Assert.Equal(PermissionKind.Shell, card.Kind);
        Assert.Equal("curl -sS -o url-fetch.html https://example.com/", card.CommandOrTarget);
        Assert.Equal("Fetch example.com to url-fetch.html", card.Title);
        Assert.Equal(["url-fetch.html", "https://example.com/"], card.Paths);
        Assert.Equal(["https://example.com/"], card.Urls);
    }

    [Fact]
    public async Task ExecuteWithWriteFixtureKeepsTheRedirectionInTheCommand()
    {
        var card = await CardFor(FromFixture("dispatch-two.permission-01.shell.request.json"));

        Assert.Equal("echo 'SPIKE-B-MARKER 60df3717' >> marker.txt", card.CommandOrTarget);
        Assert.Equal(["marker.txt"], card.Paths);
        Assert.Empty(card.Urls);
        Assert.Equal("Append marker line to marker.txt", card.Title);
    }

    [Fact]
    public async Task UrlFetchFixtureShowsTheUrl()
    {
        var card = await CardFor(FromFixture("spike-a/url-allow.01.url.request.json"));

        Assert.Equal(PermissionKind.Url, card.Kind);
        Assert.Equal("https://example.com/", card.CommandOrTarget);
        Assert.Equal(["https://example.com/"], card.Urls);
        Assert.Empty(card.Paths);
    }

    [Theory]
    [InlineData("spike-a/marker-allow.01.shell.request.json")]
    [InlineData("spike-a/marker-deny.01.shell.request.json")]
    [InlineData("spike-a/outside-allow.01.shell.request.json")]
    [InlineData("spike-a/outside-url-deny.01.shell.request.json")]
    [InlineData("spike-a/outside-url-deny.02.url.request.json")]
    [InlineData("dispatch-two.permission-02.shell.request.json")]
    public async Task EveryRecordedRequestCommandIsTheRuntimesTextByteForByte(string fixture)
    {
        var recorded = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", fixture)))!["request"]!;
        var expected = (recorded["fullCommandText"] ?? recorded["url"])!.GetValue<string>();

        var card = await CardFor(FromFixture(fixture));

        Assert.Equal(expected, card.CommandOrTarget);
        Assert.False(string.IsNullOrWhiteSpace(card.Title));
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    public async Task WhitespaceAndControlCharactersAreKeptLiterallyAndShownVisibly()
    {
        const string Command = "  echo a\tb\r\nrm -rf x\u001b[2J\u202Etxt.exe  ";

        var card = await CardFor(Shell(Command));

        Assert.Equal(Command, card.CommandOrTarget);
        Assert.Equal("  echo a\\tb\\r\\nrm -rf x\\u{001B}[2J\\u{202E}txt.exe  ", card.CommandDisplay);
    }

    [Fact]
    public async Task ACommandTheRuntimeDidNotSendIsUnknownNotEmpty()
    {
        var card = await CardFor(Shell(string.Empty));

        Assert.Null(card.CommandOrTarget);
        Assert.Null(card.CommandDisplay);
        Assert.Equal("i", card.Title);
    }

    [Fact]
    public async Task ARequestWithNoCommandStillSaysWhatIsBeingAsked()
    {
        var shell = Shell(string.Empty);
        shell.Intention = string.Empty;

        var card = await CardFor(shell);

        Assert.Equal("Run a shell command", card.Title);
        Assert.Null(card.CommandOrTarget);
    }

    [Theory]
    [InlineData("""{"kind":"custom-tool","toolCallId":"c","toolName":"deploy","toolDescription":"d"}""", PermissionKind.CustomTool, "deploy")]
    [InlineData("""{"kind":"hook","toolCallId":"c","toolName":"pre-commit"}""", PermissionKind.Hook, "pre-commit")]
    [InlineData("""{"kind":"memory","toolCallId":"c","fact":"likes tabs"}""", PermissionKind.Memory, "likes tabs")]
    [InlineData("""{"kind":"mcp","toolCallId":"c","serverName":"s","toolName":"t","toolTitle":"T","readOnly":false}""", PermissionKind.Mcp, "s/t")]
    [InlineData("""{"kind":"extension-management","toolCallId":"c","operation":"install"}""", PermissionKind.ExtensionManagement, "install")]
    [InlineData("""{"kind":"extension-env-access","toolCallId":"c","extensionName":"e","environmentVariables":["A","B"]}""", PermissionKind.ExtensionEnvAccess, "e: A, B")]
    [InlineData("""{"kind":"extension-permission-access","toolCallId":"c","extensionName":"e","capabilities":["x"]}""", PermissionKind.ExtensionPermissionAccess, "e: x")]
    public async Task EveryOtherKindGetsATitleATargetAndItsToolCallId(string json, PermissionKind kind, string target)
    {
        var card = await CardFor(FromJson(json));

        Assert.Equal(kind, card.Kind);
        Assert.Equal(target, card.CommandOrTarget);
        Assert.Equal("c", card.ToolCallId);
        Assert.False(string.IsNullOrWhiteSpace(card.Title));
    }

    [Fact]
    public async Task AnUnclassifiableRequestSaysUnknownAndNamesTheRuntimeKind()
    {
        var card = await CardFor(new PermissionRequest { Kind = "teleport" });

        Assert.Equal(PermissionKind.Unknown, card.Kind);
        Assert.Equal("Unknown request of kind 'teleport'", card.Title);
        Assert.Null(card.CommandOrTarget);
    }

    [Fact]
    public async Task AnOverLongCommandIsRejectedNotCut()
    {
        var broker = new Capture(_ => { });
        var handler = new CopilotPermissionHandler("s", broker, f => { _ = f(1); return true; }, TimeProvider.System, CancellationToken.None);

        var decision = await handler.HandleAsync(Shell(new string('a', 2001)), new PermissionInvocation());

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.False(broker.Called);
    }

    [Fact]
    public async Task AnOverLongCommandIsJournaledAsARefusalWithLengthsButNotContent()
    {
        var events = new List<Workbench.Core.Runtime.RuntimeEvent>();
        var broker = new Capture(_ => { });
        var handler = new CopilotPermissionHandler("s", broker, f => { events.Add(f(events.Count + 1)); return true; }, TimeProvider.System, CancellationToken.None);
        var request = Shell("SECRET-" + new string('a', 4000));
        request.ToolCallId = "call-9";

        _ = await handler.HandleAsync(request, new PermissionInvocation());

        var requested = Assert.IsType<Workbench.Core.Runtime.PermissionRequested>(events[0]);
        var resolved = Assert.IsType<Workbench.Core.Runtime.PermissionResolved>(events[1]);
        Assert.Equal(requested.ApprovalId, resolved.ApprovalId);
        Assert.Equal(ApprovalState.Denied, resolved.Outcome);
        Assert.Equal(PermissionKind.Shell, requested.Kind);
        Assert.Equal("call-9", requested.ToolCallId);
        Assert.Contains("command=4007", requested.Request!.Title, StringComparison.Ordinal);
        Assert.Null(requested.Request.CommandOrTarget);
        Assert.DoesNotContain("SECRET", requested.Request.Title, StringComparison.Ordinal);
        Assert.False(broker.Called);
    }

    private sealed class Capture(Action<ApprovalRequest> seen) : IApprovalBroker
    {
        public bool Called { get; private set; }

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Called = true;
            seen(request);
            return Task.FromResult(ApprovalResolution.Denied);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }
}

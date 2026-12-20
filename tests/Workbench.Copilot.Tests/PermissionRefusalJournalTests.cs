using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Journal;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;
using Workbench.Core.Sessions;

#pragma warning disable GHCP001

namespace Workbench.Copilot.Tests;

/// <summary>
/// Bishop R2 on #236, spec 2.9: a request the handler refuses unseen is journaled as refused unseen,
/// never as "not sent by the runtime, so only Deny was offered". The payload was sent and no card was
/// shown. The events come from the real handler and go through the real recorder; the journal writer
/// only captures what is appended. No payload text ever reaches the journal.
/// </summary>
public sealed class PermissionRefusalJournalTests
{
    private const string Category = "181";

    private sealed class Broker : IApprovalBroker
    {
        public int Requests { get; private set; }

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Requests++;
            return Task.FromResult(ApprovalResolution.Allowed);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }

    private sealed class CapturingWriter(SessionId id) : ISessionJournalWriter
    {
        public List<TranscriptEntry> Entries { get; } = [];

        public SessionId SessionId => id;

        public string Path => "memory";

        public void AppendEntry(TranscriptEntry entry) => Entries.Add(entry);

        public void AppendState(SessionStatusChanged change)
        {
        }

        public void Complete(JournalEnd end)
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Runs the request through the handler and every event it publishes through a recorder; returns the journaled request entry.</summary>
    private static async Task<string> JournaledRequestText(PermissionRequest request)
    {
        var events = new List<RuntimeEvent>();
        var broker = new Broker();
        var handler = new CopilotPermissionHandler("s", broker, f => { events.Add(f(events.Count + 1)); return true; }, TimeProvider.System, CancellationToken.None);

        var decision = await handler.HandleAsync(request, new PermissionInvocation());

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.Equal(0, broker.Requests);
        var session = new Session(SessionId.New(), "/work/project", "Fix the build", TimeProvider.System);
        session.TransitionTo(SessionStatus.Running);
        using var writer = new CapturingWriter(session.Id);
        var recorder = new TranscriptRecorder(session, writer);
        foreach (var runtimeEvent in events)
        {
            recorder.Apply(runtimeEvent);
        }

        var approvals = writer.Entries.Where(entry => entry.Kind == TranscriptEntryKind.Approval).ToList();
        Assert.Equal(2, approvals.Count);
        return approvals[0].Text;
    }

    private static void AssertRefusedUnseenEntry(string text)
    {
        Assert.Contains("\nPayload: not shown, the request was refused unseen", text, StringComparison.Ordinal);
        Assert.DoesNotContain("not sent by the runtime", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Deny was offered", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", text, StringComparison.Ordinal);
    }

    private static PermissionRequestWrite Write(string diff, string fileName = "/work/a.txt") => new()
    {
        ToolCallId = "c",
        Intention = "Edit a file",
        FileName = fileName,
        Diff = diff,
        CanOfferSessionApproval = false,
    };

    [Theory]
    [InlineData("write")]
    [InlineData("mcp")]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task ACeilingRefusalIsJournaledAsRefusedUnseenNotAsNotSent(string kind)
    {
        PermissionRequest request = kind == "write"
            ? Write("SECRET" + new string('d', ApprovalPayload.Ceiling - 5))
            : new PermissionRequestMcp
            {
                ToolCallId = "c",
                ServerName = "files",
                ToolName = "put",
                ToolTitle = "Put",
                ReadOnly = false,
                Args = System.Text.Json.JsonDocument.Parse("\"SECRET" + new string('a', ApprovalPayload.Ceiling - 7) + "\"").RootElement.Clone(),
            };

        var text = await JournaledRequestText(request);

        Assert.Contains("262,145 characters long, more than the 262,144 allowed", text, StringComparison.Ordinal);
        AssertRefusedUnseenEntry(text);
    }

    [Fact]
    [Trait("Security", "SEC-02")]
    [Trait("Category", Category)]
    public async Task AFieldLengthRefusalOfAWriteIsJournaledAsRefusedUnseenNotAsNotSent()
    {
        var text = await JournaledRequestText(Write("+SECRET", "/work/" + new string('p', 2001)));

        Assert.Contains("a field is longer than 2000 characters (field lengths: file=2007)", text, StringComparison.Ordinal);
        AssertRefusedUnseenEntry(text);
    }
}

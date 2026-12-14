using Workbench.Core.Runtime;
using Workbench.Core.SquadContext;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.SquadContext;

/// <summary>
/// Acceptance criterion: an invalid agent name never reaches the runtime, proven by test. The
/// checklist's <c>Sec11_InvalidAgentName_NeverReachesRuntime</c> and
/// <c>Sec02_AgentOrModelNameShapedLikeFlag_IsRejected</c> (CA1707 bars the underscore).
/// </summary>
/// <remarks>
/// Two layers: the detector drops the name with a warning, and <see cref="SessionStartRequest"/>
/// refuses to carry a name that fails SEC-11, so no caller can hand one to an
/// <see cref="ISessionRuntime"/> even by skipping the detector.
/// </remarks>
public sealed class InvalidNameNeverReachesTheRuntimeTests : IDisposable
{
    private readonly ProjectTree _tree = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _tree.Dispose();

    [Theory]
    [MemberData(nameof(InvalidNames.Clr), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    [Trait("Security", "SEC-02")]
    public async Task InvalidAgentNameNeverReachesTheRuntime(string name)
    {
        var repo = _tree.SquadDirectory(_tree.GitRepository(_tree.Dir("repo")));
        _tree.ProjectFile(repo, $$"""{ "agent": {{System.Text.Json.JsonSerializer.Serialize(name)}} }""");
        var runtime = new RecordingRuntime();

        var detection = await _tree.Detector().DetectAsync(new ProjectDetectionRequest(repo, Agent: name), Ct);
        await using (await runtime.StartAsync(RequestFor(detection), Ct))
        {
        }

        var received = Assert.Single(runtime.Requests);
        Assert.Equal(AgentSelection.SquadAgent, received.Agent);
        Assert.Null(received.Model);
        Assert.Equal(2, detection.Selection.Warnings.Count(warning => warning.Kind == SelectionWarningKind.InvalidAgentName));
    }

    [Theory]
    [MemberData(nameof(InvalidNames.Clr), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    [Trait("Security", "SEC-02")]
    public void StartRequestRefusesAnInvalidAgentOrModel(string name)
    {
        var broker = new FakeApprovalBroker();

        var agent = Assert.Throws<ArgumentException>(() =>
            new SessionStartRequest { WorkingDirectory = _tree.Home, ApprovalBroker = broker, Prompt = "p", Agent = name });
        var model = Assert.Throws<ArgumentException>(() =>
            new SessionStartRequest { WorkingDirectory = _tree.Home, ApprovalBroker = broker, Prompt = "p", Model = name });

        Assert.Equal(nameof(SessionStartRequest.Agent), agent.ParamName);
        Assert.Equal(nameof(SessionStartRequest.Model), model.ParamName);
        if (name.Trim().Length >= 3)
        {
            Assert.DoesNotContain(name, agent.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("squad")]
    [InlineData("a")]
    [InlineData("claude-sonnet-5.5")]
    [InlineData("gpt_6.0-mini")]
    [Trait("Security", "SEC-11")]
    public void StartRequestCarriesAValidName(string name)
    {
        var request = new SessionStartRequest
        {
            WorkingDirectory = _tree.Home,
            ApprovalBroker = new FakeApprovalBroker(),
            Prompt = "p",
            Agent = name,
            Model = name,
        };

        Assert.Equal((name, name), (request.Agent, request.Model));
        Assert.Null((request with { Agent = null, Model = null }).Agent);
    }

    /// <summary>What a session manager will do with a detection (WB-027): copy the names across.</summary>
    private static SessionStartRequest RequestFor(ProjectDetection detection) => new()
    {
        WorkingDirectory = detection.Project.WorkingDirectory,
        ApprovalBroker = new FakeApprovalBroker(),
            Prompt = "p",
        Agent = detection.Selection.Agent,
        Model = detection.Selection.Model,
    };

    /// <summary>Records every request, then plays a short fake session.</summary>
    private sealed class RecordingRuntime : ISessionRuntime
    {
        private readonly FakeSessionRuntime _inner = new(ScenarioCatalog.Load("plain-completion"));

        public List<SessionStartRequest> Requests { get; } = [];

        public RuntimeCapabilities Capabilities => _inner.Capabilities;

        public async Task<IRuntimeSession> StartAsync(SessionStartRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return await ((ISessionRuntime)_inner).StartAsync(request, ct);
        }
    }
}

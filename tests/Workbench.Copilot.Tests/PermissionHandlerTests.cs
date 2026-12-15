using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Runtime.Copilot;

namespace Workbench.Copilot.Tests;

public sealed class PermissionHandlerTests
{
    private sealed class Broker(Func<ApprovalRequest, CancellationToken, Task<ApprovalResolution>> decide) : IApprovalBroker
    {
        public List<ApprovalRequest> Requests { get; } = [];

        public IReadOnlyList<ApprovalRequest> Pending => [];

        public Task<ApprovalResolution> RequestAsync(ApprovalRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return decide(request, ct);
        }

        public void Decide(ApprovalId id, ApprovalDecision decision) => throw new NotSupportedException();
    }

    private sealed class Harness
    {
        public List<RuntimeEvent> Events { get; } = [];

        public bool FailPublishAt { get; set; }

        public int FailOn { get; set; } = -1;

        private long _sequence;

        public bool Publish(Func<long, RuntimeEvent> create)
        {
            if (Events.Count == FailOn)
            {
                return false;
            }

            Events.Add(create(++_sequence));
            return true;
        }
    }

    private static PermissionRequestShell Shell(string command = "echo hi") => new()
    {
        CanOfferSessionApproval = true,
        Commands = [],
        FullCommandText = command,
        HasWriteFileRedirection = false,
        Intention = "say hi",
        PossiblePaths = [],
        PossibleUrls = [],
        ToolCallId = "call-1",
    };

    private static Task<PermissionDecision> Run(CopilotPermissionHandler handler, PermissionRequest? request = null) =>
        handler.HandleAsync(request ?? Shell(), new PermissionInvocation());

    private static CopilotPermissionHandler Handler(Broker broker, Harness harness, CancellationTokenSource? session = null) =>
        new("s1", broker, harness.Publish, TimeProvider.System, session?.Token ?? CancellationToken.None);

    [Fact]
    public async Task AllowOnceWithItsResolvedEventIsApprovedOnce()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));

        var decision = await Run(Handler(broker, harness));

        Assert.IsType<PermissionDecisionApproveOnce>(decision);
        var requested = Assert.IsType<PermissionRequested>(harness.Events[0]);
        var resolved = Assert.IsType<PermissionResolved>(harness.Events[1]);
        Assert.Equal(requested.ApprovalId, resolved.ApprovalId);
        Assert.Equal(ApprovalState.Allowed, resolved.Outcome);
        Assert.Equal(PermissionKind.Shell, requested.Kind);
        Assert.Equal("echo hi", broker.Requests[0].CommandOrTarget);
        Assert.Equal(requested.ApprovalId, broker.Requests[0].Id);
    }

    [Theory]
    [InlineData(ApprovalState.Denied)]
    [InlineData(ApprovalState.Expired)]
    [InlineData(ApprovalState.Cancelled)]
    public async Task EveryDenyResolutionIsRejectedAndKeepsItsState(ApprovalState state)
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(new ApprovalResolution(ApprovalDecision.Deny, state)));

        var decision = await Run(Handler(broker, harness));

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.Equal(state, Assert.IsType<PermissionResolved>(harness.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task ANullResultIsRejected()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult<ApprovalResolution>(null!));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task AnInvalidResolutionIsRejected()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(new ApprovalResolution(ApprovalDecision.AllowOnce, ApprovalState.Denied)));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task AnExceptionFromTheBrokerIsRejected()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => throw new InvalidOperationException("boom"));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    public async Task AFaultedTaskIsRejected()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromException<ApprovalResolution>(new InvalidOperationException("boom")));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    public async Task ACancelledTaskIsRejected()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromCanceled<ApprovalResolution>(new CancellationToken(true)));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task ACancelledSessionTokenIsRejectedWithoutAskingTheBroker()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness, cts)));
        Assert.Empty(broker.Requests);
    }

    [Fact]
    public async Task ASessionCancelledWhilePendingIsRejected()
    {
        var harness = new Harness();
        using var cts = new CancellationTokenSource();
        var broker = new Broker(async (_, ct) =>
        {
            await cts.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return ApprovalResolution.Allowed;
        });

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness, cts)));
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task AllowIsWithheldWhenTheResolvedEventWasNotYielded()
    {
        var harness = new Harness { FailOn = 1 };
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
    }

    [Fact]
    public async Task AnUnpublishedRequestEventIsRejectedWithoutAskingTheBroker()
    {
        var harness = new Harness { FailOn = 0 };
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));

        Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, harness)));
        Assert.Empty(broker.Requests);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task AnUnknownKindIsRejectedEvenIfTheBrokerAllows()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));

        var decision = await Run(Handler(broker, harness), new PermissionRequest { Kind = "something-new" });

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.NotEqual(ApprovalState.Allowed, Assert.IsType<PermissionResolved>(harness.Events[1]).Outcome);
    }

    [Fact]
    [Trait("Security", "SEC-01")]
    public async Task OnlyApproveOnceOrRejectIsEverReturned()
    {
        var harness = new Harness();
        foreach (var resolution in new[] { ApprovalResolution.Allowed, ApprovalResolution.Denied, ApprovalResolution.Expired, ApprovalResolution.Cancelled })
        {
            var broker = new Broker((_, _) => Task.FromResult(resolution));

            var decision = await Run(Handler(broker, harness));

            Assert.True(decision is PermissionDecisionApproveOnce or PermissionDecisionReject, decision.GetType().Name);
        }
    }

    [Fact]
    public async Task ACommandOverTheLimitIsRejectedWithoutAskingEvenIfTheDangerousPartIsPastIt()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));
        var padded = "echo " + new string(' ', 2100) + "; rm -rf ~";

        var decision = await Run(Handler(broker, harness), Shell(padded));

        Assert.IsType<PermissionDecisionReject>(decision);
        Assert.Empty(broker.Requests);
    }

    [Fact]
    public async Task ACommandAtTheLimitIsStillShownWhole()
    {
        var harness = new Harness();
        var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));
        var command = new string('a', 2000);

        var decision = await Run(Handler(broker, harness), Shell(command));

        Assert.IsType<PermissionDecisionApproveOnce>(decision);
        Assert.Equal(command, broker.Requests[0].CommandOrTarget);
    }

    [Fact]
    public async Task AnOverLongPossiblePathOrUrlIsRejectedWithoutAsking()
    {
        var long1 = new string('p', 2001);
        var path = Shell();
        path.PossiblePaths = [long1];
        var url = Shell();
        url.PossibleUrls = [new PermissionRequestShellPossibleUrl { Url = "https://x/" + long1 }];

        foreach (var request in new PermissionRequest[] { path, url })
        {
            var broker = new Broker((_, _) => Task.FromResult(ApprovalResolution.Allowed));

            Assert.IsType<PermissionDecisionReject>(await Run(Handler(broker, new Harness()), request));
            Assert.Empty(broker.Requests);
        }
    }
}

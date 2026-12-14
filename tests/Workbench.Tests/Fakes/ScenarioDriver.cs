using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Fakes;

/// <summary>
/// Plays a scenario end to end against the fake runtime, playing the human as the scenario's
/// <see cref="ScenarioRun"/> says, with a <see cref="ManualTimeProvider"/> moved from timer to
/// timer so no delay really passes (WB-013).
/// </summary>
/// <remarks>
/// While it reads, it checks the one rule a finished event list cannot show: a consumer of
/// <see cref="PermissionRequested"/> finds the request already registered with the broker,
/// pending unless it has since been resolved (an always-denied kind is never pending and is
/// recorded as Denied).
/// </remarks>
internal static class ScenarioDriver
{
    public static async Task<ScenarioResult> RunAsync(Scenario scenario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        var time = new ManualTimeProvider();
        var broker = new FakeApprovalBroker();
        var runtime = new FakeSessionRuntime(scenario, time);
        var tracker = new SessionStateTracker();
        var events = new List<RuntimeEvent>();
        var run = scenario.Run ?? new ScenarioRun();
        var decisions = new Queue<ScenarioDecision>(run.Decisions);
        var inputs = new Queue<string>(run.Inputs);
        var announcedNotPending = new List<string>();

        await using var session = await runtime.StartAsync(
            new SessionStartRequest { WorkingDirectory = Path.GetTempPath(), ApprovalBroker = broker, Prompt = "p" },
            ct);
        var processIds = session.ProcessIds.ToArray();

        using var clock = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var advancing = AdvanceTimeAsync(time, clock.Token);

        var stopped = false;
        var deciding = false;
        ApprovalId? awaitingResolution = null;

        await foreach (var runtimeEvent in session.Events.WithCancellation(ct))
        {
            events.Add(runtimeEvent);
            tracker.Apply(runtimeEvent);

            switch (runtimeEvent)
            {
                case PermissionRequested requested:
                    // Registered before the yield: the broker knows it. It is pending unless it has
                    // already been resolved (for example cancelled by the end of the session).
                    var isPending = broker.Pending.Any(request => request.Id == requested.ApprovalId);
                    var state = broker.StateOf(requested.ApprovalId);
                    var registered = PermissionKinds.IsAlwaysDenied(requested.Kind)
                        ? !isPending && state == ApprovalState.Denied
                        : state is not null && (isPending || state != ApprovalState.Pending);
                    if (!registered)
                    {
                        announcedNotPending.Add($"{requested.ApprovalId} ({requested.Kind}) pending={isPending} state={state}");
                    }

                    break;
                case PermissionResolved resolved when resolved.ApprovalId == awaitingResolution:
                    awaitingResolution = null;
                    break;
                case AwaitingInput when inputs.Count > 0:
                    await session.SendAsync(inputs.Dequeue(), ct);
                    tracker.UserInput();
                    break;
            }

            if (!stopped && awaitingResolution is null && decisions.Count > 0
                && (deciding || tracker.PendingApprovals >= run.DecideWhenPending))
            {
                var next = decisions.Peek();
                if (session.ApprovalIdOf(next.Approval) is { } id && broker.Pending.Any(request => request.Id == id))
                {
                    decisions.Dequeue();
                    deciding = true;
                    awaitingResolution = id;
                    if (next.Decision == HumanDecision.Expire)
                    {
                        broker.Expire(id);
                    }
                    else
                    {
                        broker.Decide(id, next.Decision == HumanDecision.Allow ? ApprovalDecision.AllowOnce : ApprovalDecision.Deny);
                    }
                }
            }

            if (!stopped && run.StopAfterEvents == events.Count)
            {
                stopped = true;
                tracker.BeginStop();
                await session.StopAsync(ct);
            }
        }

        if (stopped)
        {
            tracker.EndStop();
        }

        // Read before the session is disposed: the sequence has ended, so the tree must be gone.
        var agent = session.AgentProcess;
        var processesEnded = agent is null
            || (agent.AgentHasExited && agent.ChildHasExited && agent.BothEnded.IsCompletedSuccessfully);

        await clock.CancelAsync();
        try
        {
            await advancing;
        }
        catch (OperationCanceledException)
        {
            // The clock stops with the run.
        }

        Assert.True(
            announcedNotPending.Count == 0,
            "PermissionRequested was yielded for a request the broker did not hold (or held an always-denied one): "
            + string.Join(", ", announcedNotPending));

        return new ScenarioResult(
            events,
            tracker.States,
            session.ReturnedDecisions.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            processIds,
            broker.Pending.Count,
            processesEnded);
    }

    /// <summary>Moves the clock to each timer as soon as one is armed, until cancelled.</summary>
    private static async Task AdvanceTimeAsync(ManualTimeProvider time, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await time.AdvanceToNextTimerAsync(ct);
        }
    }
}

/// <summary>What a scenario run produced.</summary>
internal sealed record ScenarioResult(
    IReadOnlyList<RuntimeEvent> Events,
    IReadOnlyList<SessionStatus> States,
    IReadOnlyDictionary<string, ApprovalDecision> Returned,
    IReadOnlyList<int> ProcessIds,
    int PendingAfterRun,
    bool ProcessesEnded);

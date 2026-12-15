using Workbench.Core.Approvals;
using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Runtime;

/// <summary>
/// WB-012 acceptance criterion: every runtime event maps to a transcript entry kind or a state
/// change in spec 2.9, with no exemption, and the conditional approval rules of 2.9 hold.
/// </summary>
public sealed class RuntimeEventMapTests
{
    private static readonly HashSet<Type> ConcreteEventTypes = typeof(RuntimeEvent).Assembly.GetTypes()
        .Where(type => type.IsSubclassOf(typeof(RuntimeEvent)) && !type.IsAbstract)
        .ToHashSet();

    private static readonly SessionStatus[] HostDriven = [SessionStatus.Starting, SessionStatus.Stopping, SessionStatus.Stopped];

    private static readonly int[] PendingCounts = [0, 1, 2];

    private static readonly SessionStatus[] Closed =
        [SessionStatus.Stopping, SessionStatus.Stopped, SessionStatus.Completed, SessionStatus.Failed];

    [Fact]
    public void EveryConcreteRuntimeEventTypeIsInTheMap()
    {
        var unmapped = ConcreteEventTypes.Where(type => !RuntimeEventMap.Effects.ContainsKey(type)).Select(type => type.Name);
        var stale = RuntimeEventMap.Effects.Keys.Where(type => !ConcreteEventTypes.Contains(type)).Select(type => type.Name);

        Assert.Empty(unmapped);
        Assert.Empty(stale);
    }

    [Fact]
    public void EveryEventTypeMapsToAnEntryKindOrAStateChange()
    {
        var mapsToNothing = RuntimeEventMap.Effects
            .Where(pair => pair.Value.Entry is null && pair.Value.Status is null)
            .Select(pair => pair.Key.Name);

        Assert.Empty(mapsToNothing);
    }

    [Fact]
    public void ThereIsNoLogOnlyEventType()
    {
        // Unmappable runtime events are logged by the adapter and never yielded (ADR-0004 EventStream).
        Assert.DoesNotContain(ConcreteEventTypes, type => type.Name.Contains("Unmapped", StringComparison.Ordinal)
            || type.Name.Contains("Unknown", StringComparison.Ordinal));
    }

    [Fact]
    public void TheHierarchyCoversTheEventsTheIssueLists()
    {
        Type[] required =
        [
            typeof(AssistantText), typeof(ToolCallStarted), typeof(ToolCallFinished), typeof(PermissionRequested),
            typeof(AwaitingInput), typeof(MemberDispatchStarted), typeof(MemberDispatchFinished),
            typeof(SessionCompleted), typeof(SessionFailed),
        ];

        Assert.All(required, type => Assert.Contains(type, ConcreteEventTypes));
    }

    [Theory]
    [InlineData(typeof(AssistantText), TranscriptEntryKind.Assistant)]
    [InlineData(typeof(ToolCallStarted), TranscriptEntryKind.ToolCall)]
    [InlineData(typeof(ToolCallFinished), TranscriptEntryKind.ToolResult)]
    [InlineData(typeof(PermissionRequested), TranscriptEntryKind.Approval)]
    [InlineData(typeof(PermissionResolved), TranscriptEntryKind.Approval)]
    [InlineData(typeof(MemberDispatchStarted), TranscriptEntryKind.MemberDispatch)]
    [InlineData(typeof(MemberDispatchFinished), TranscriptEntryKind.MemberDispatch)]
    [InlineData(typeof(SessionNotice), TranscriptEntryKind.System)]
    [InlineData(typeof(SessionFailed), TranscriptEntryKind.System)]
    public void EntryProducingEventsMapToTheir29EntryKind(Type eventType, TranscriptEntryKind expected)
    {
        Assert.Equal(expected, RuntimeEventMap.Effects[eventType].Entry);
    }

    [Theory]
    [InlineData(typeof(PermissionRequested), SessionStatus.AwaitingApproval)]
    [InlineData(typeof(PermissionResolved), SessionStatus.Running)]
    [InlineData(typeof(AwaitingInput), SessionStatus.AwaitingInput)]
    [InlineData(typeof(SessionCompleted), SessionStatus.Completed)]
    [InlineData(typeof(SessionFailed), SessionStatus.Failed)]
    public void StateChangingEventsMoveToTheir29State(Type eventType, SessionStatus expected)
    {
        Assert.Equal(expected, RuntimeEventMap.Effects[eventType].Status);
    }

    /// <summary>
    /// The session state machine of spec 2.9, written out once, edge by edge:
    /// <code>
    /// Starting -> Running
    /// Running -> AwaitingApproval -> Running
    /// Running -> AwaitingInput -> Running
    /// Running | AwaitingApproval | AwaitingInput -> Stopping -> Stopped
    /// Running -> Completed
    /// Starting | Running | AwaitingApproval | AwaitingInput -> Failed
    /// </code>
    /// </summary>
    private static readonly HashSet<(SessionStatus From, SessionStatus To)> SpecEdges =
    [
        (SessionStatus.Starting, SessionStatus.Running),
        (SessionStatus.Running, SessionStatus.AwaitingApproval),
        (SessionStatus.AwaitingApproval, SessionStatus.Running),
        (SessionStatus.Running, SessionStatus.AwaitingInput),
        (SessionStatus.AwaitingInput, SessionStatus.Running),
        (SessionStatus.Running, SessionStatus.Stopping),
        (SessionStatus.AwaitingApproval, SessionStatus.Stopping),
        (SessionStatus.AwaitingInput, SessionStatus.Stopping),
        (SessionStatus.Stopping, SessionStatus.Stopped),
        (SessionStatus.Running, SessionStatus.Completed),
        (SessionStatus.Starting, SessionStatus.Failed),
        (SessionStatus.Running, SessionStatus.Failed),
        (SessionStatus.AwaitingApproval, SessionStatus.Failed),
        (SessionStatus.AwaitingInput, SessionStatus.Failed),
    ];

    /// <summary>
    /// Exhaustive: every event sample, from every state, with 0, 1 or 2 other pending approvals.
    /// Any state change EffectOf returns must be an edge of 2.9 (a change to the current state
    /// is not a change, and is reported too: EffectOf must return null for it).
    /// </summary>
    [Fact]
    public void EveryStateChangeIsA29Edge()
    {
        var violations =
            from runtimeEvent in SampleOfEveryType()
            from current in Enum.GetValues<SessionStatus>()
            from pending in PendingCounts
            let status = RuntimeEventMap.EffectOf(runtimeEvent, current, pending).Status
            where status is { } next && !SpecEdges.Contains((current, next))
            select $"{Describe(runtimeEvent)} from {current} with {pending} pending -> {status}";

        Assert.Empty(violations);
    }

    /// <summary>
    /// The edges the runtime drives are all reachable: the exhaustive check above cannot pass
    /// only because EffectOf changes nothing.
    /// </summary>
    [Fact]
    public void EveryRuntimeDrivenEdgeIsProduced()
    {
        var produced = (
            from runtimeEvent in SampleOfEveryType()
            from current in Enum.GetValues<SessionStatus>()
            from pending in PendingCounts
            let status = RuntimeEventMap.EffectOf(runtimeEvent, current, pending).Status
            where status is not null
            select (current, status!.Value)).ToHashSet();

        // Every 2.9 edge but Starting -> Running and AwaitingInput -> Running (the host's start
        // and send) and the stop edges (the host's StopAsync).
        var hostOnly = new HashSet<(SessionStatus, SessionStatus)>
        {
            (SessionStatus.Starting, SessionStatus.Running),
            (SessionStatus.AwaitingInput, SessionStatus.Running),
        };
        var runtimeDriven = SpecEdges.Where(edge => !HostDriven.Contains(edge.To) && !hostOnly.Contains(edge)).ToHashSet();

        Assert.Equal(runtimeDriven, produced);
    }

    [Theory]
    [InlineData(SessionStatus.Starting)]
    [InlineData(SessionStatus.AwaitingApproval)]
    [InlineData(SessionStatus.AwaitingInput)]
    public void AwaitingInputAndCompletedChangeStateOnlyFromRunning(SessionStatus current)
    {
        var at = DateTimeOffset.UnixEpoch;

        Assert.Null(RuntimeEventMap.EffectOf(new AwaitingInput { Sequence = 1, Timestamp = at }, current, 0).Status);
        Assert.Null(RuntimeEventMap.EffectOf(new SessionCompleted { Sequence = 1, Timestamp = at }, current, 0).Status);
        Assert.Equal(
            SessionStatus.AwaitingInput,
            RuntimeEventMap.EffectOf(new AwaitingInput { Sequence = 1, Timestamp = at }, SessionStatus.Running, 0).Status);
        Assert.Equal(
            SessionStatus.Completed,
            RuntimeEventMap.EffectOf(new SessionCompleted { Sequence = 1, Timestamp = at }, SessionStatus.Running, 0).Status);
    }

    [Theory]
    [InlineData(SessionStatus.Starting)]
    [InlineData(SessionStatus.AwaitingApproval)]
    [InlineData(SessionStatus.AwaitingInput)]
    public void PermissionRequestedChangesStateOnlyFromRunning(SessionStatus current)
    {
        // 2.9 has Running -> AwaitingApproval only; a second request while AwaitingApproval stays there.
        Assert.Null(RuntimeEventMap.EffectOf(Requested(PermissionKind.Shell), current, 0).Status);
    }

    [Fact]
    public void EventsNeverMoveASessionIntoAHostDrivenState()
    {
        // Starting, Stopping and Stopped follow from the host's own calls (2.9), never from the runtime.
        var violations =
            from runtimeEvent in SampleOfEveryType()
            from current in Enum.GetValues<SessionStatus>()
            from pending in PendingCounts
            let status = RuntimeEventMap.EffectOf(runtimeEvent, current, pending).Status
            where status is { } s && HostDriven.Contains(s)
            select $"{runtimeEvent.GetType().Name} from {current}";

        Assert.Empty(violations);
        Assert.DoesNotContain(RuntimeEventMap.Effects, pair => pair.Value.Status is { } s && HostDriven.Contains(s));
    }

    [Fact]
    public void NoEventChangesAStoppingOrTerminalSession()
    {
        var violations =
            from runtimeEvent in SampleOfEveryType()
            from current in Closed
            let effect = RuntimeEventMap.EffectOf(runtimeEvent, current, 0)
            where effect.Status is not null
            select $"{runtimeEvent.GetType().Name} from {current} -> {effect.Status}";

        Assert.Empty(violations);
    }

    [Fact]
    public void EffectOfKeepsEachTypesEntryKind()
    {
        Assert.All(SampleOfEveryType(), runtimeEvent =>
            Assert.All(Enum.GetValues<SessionStatus>(), current =>
                Assert.Equal(
                    RuntimeEventMap.Effects[runtimeEvent.GetType()].Entry,
                    RuntimeEventMap.EffectOf(runtimeEvent, current, 0).Entry)));
    }

    [Fact]
    public void PermissionRequestedMovesARunningSessionToAwaitingApproval()
    {
        var effect = RuntimeEventMap.EffectOf(Requested(PermissionKind.Shell), SessionStatus.Running, 0);

        Assert.Equal(new RuntimeEventEffect(TranscriptEntryKind.Approval, SessionStatus.AwaitingApproval), effect);
    }

    [Theory]
    [InlineData(PermissionKind.Unknown)]
    [InlineData((PermissionKind)999)]
    public void PermissionRequestedForAnAlwaysDeniedKindIsASystemEntryOnly(PermissionKind kind)
    {
        foreach (var current in new[] { SessionStatus.Running, SessionStatus.AwaitingApproval, SessionStatus.AwaitingInput })
        {
            var effect = RuntimeEventMap.EffectOf(Requested(kind), current, 0);

            Assert.Equal(new RuntimeEventEffect(TranscriptEntryKind.Approval, null), effect);
        }
    }

    [Theory]
    [InlineData(ApprovalState.Allowed)]
    [InlineData(ApprovalState.Denied)]
    [InlineData(ApprovalState.Expired)]
    public void PermissionResolvedReturnsToRunningOnlyWhenNoOtherApprovalIsPending(ApprovalState outcome)
    {
        Assert.Equal(SessionStatus.Running, RuntimeEventMap.EffectOf(Resolved(outcome), SessionStatus.AwaitingApproval, 0).Status);
        Assert.Null(RuntimeEventMap.EffectOf(Resolved(outcome), SessionStatus.AwaitingApproval, 1).Status);
        Assert.Null(RuntimeEventMap.EffectOf(Resolved(outcome), SessionStatus.AwaitingApproval, 3).Status);
    }

    [Theory]
    [InlineData(SessionStatus.Starting)]
    [InlineData(SessionStatus.Running)]
    [InlineData(SessionStatus.AwaitingInput)]
    public void PermissionResolvedMovesToRunningOnlyFromAwaitingApproval(SessionStatus current)
    {
        // An always-denied request is resolved while the session is still Running.
        Assert.Null(RuntimeEventMap.EffectOf(Resolved(ApprovalState.Denied), current, 0).Status);
    }

    [Fact]
    public void CancelledResolutionChangesNoState()
    {
        Assert.All(Enum.GetValues<SessionStatus>(), current =>
            Assert.Equal(
                new RuntimeEventEffect(TranscriptEntryKind.Approval, null),
                RuntimeEventMap.EffectOf(Resolved(ApprovalState.Cancelled), current, 0)));
    }

    [Fact]
    public void EveryEntryKindButUserComesFromTheRuntime()
    {
        // The host records the user's own input when it sends it; a runtime event never creates a user entry.
        var produced = RuntimeEventMap.Effects.Values.Select(effect => effect.Entry).OfType<TranscriptEntryKind>().ToHashSet();
        var expected = Enum.GetValues<TranscriptEntryKind>().Where(kind => kind != TranscriptEntryKind.User).ToHashSet();

        Assert.Equal(expected, produced);
    }

    [Fact]
    public void TheSampleCoversEveryEventType()
    {
        Assert.Equal(ConcreteEventTypes, SampleOfEveryType().Select(runtimeEvent => runtimeEvent.GetType()).ToHashSet());
    }

    private static string Describe(RuntimeEvent runtimeEvent) => runtimeEvent switch
    {
        PermissionRequested requested => $"{nameof(PermissionRequested)}({requested.Kind})",
        PermissionResolved resolved => $"{nameof(PermissionResolved)}({resolved.Outcome})",
        _ => runtimeEvent.GetType().Name,
    };

    private static PermissionRequested Requested(PermissionKind kind) =>
        new() { Sequence = 1, Timestamp = DateTimeOffset.UnixEpoch, ApprovalId = ApprovalId.New(), Kind = kind };

    private static PermissionResolved Resolved(ApprovalState outcome) =>
        new() { Sequence = 1, Timestamp = DateTimeOffset.UnixEpoch, ApprovalId = ApprovalId.New(), Outcome = outcome };

    private static RuntimeEvent[] SampleOfEveryType()
    {
        var at = DateTimeOffset.UnixEpoch;
        var member = new RuntimeMember("agent-1", "member");
        return
        [
            new AssistantText { Sequence = 1, Timestamp = at, MessageId = "m", Text = "t", IsFinal = true },
            new ToolCallStarted { Sequence = 1, Timestamp = at, ToolCallId = "c", ToolName = "shell" },
            new ToolCallFinished { Sequence = 1, Timestamp = at, ToolCallId = "c", Succeeded = true },
            Requested(PermissionKind.Shell),
            Requested(PermissionKind.Unknown),
            Resolved(ApprovalState.Allowed),
            Resolved(ApprovalState.Denied),
            Resolved(ApprovalState.Expired),
            Resolved(ApprovalState.Cancelled),
            new AwaitingInput { Sequence = 1, Timestamp = at },
            new MemberDispatchStarted { Sequence = 1, Timestamp = at, ToolCallId = "d", Dispatched = member },
            new MemberDispatchFinished
            {
                Sequence = 1, Timestamp = at, ToolCallId = "d", Dispatched = member, Outcome = MemberDispatchOutcome.Finished,
            },
            new SessionNotice { Sequence = 1, Timestamp = at, Kind = SessionNoticeKind.Info },
            new SessionCompleted { Sequence = 1, Timestamp = at },
            new SessionFailed { Sequence = 1, Timestamp = at, Reason = "r" },
        ];
    }
}

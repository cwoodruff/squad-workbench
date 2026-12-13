using System.Reflection;
using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-019: a <see cref="Session"/> moves only along the 2.9 edges, rejects every other move with
/// a clear error and no side effect, raises one domain event per state change, cannot leave a
/// terminal state, and keeps the 2.9 approval rules.
/// </summary>
public sealed class SessionTests
{
    private static readonly SessionStatus[] AllStatuses = Enum.GetValues<SessionStatus>();

    private readonly ManualTimeProvider _time = new();

    public static TheoryData<SessionStatus, SessionStatus> LegalTransitions => SessionStateMachineTests.LegalTransitions;

    /// <summary>Built from the hand-written 2.9 matrix, not from the code under test.</summary>
    public static TheoryData<SessionStatus, SessionStatus> IllegalTransitionsFromReachableStates =>
        SessionStateMachineTests.IllegalTransitions;

    public static TheoryData<SessionStatus> TerminalStatuses => SessionStateMachineTests.TerminalStatuses;

    [Fact]
    public void NewSessionIsStarting()
    {
        var session = NewSession();

        Assert.Equal(SessionStatus.Starting, session.Status);
        Assert.Equal(ManualTimeProvider.DefaultStart, session.CreatedAt);
        Assert.Equal(ManualTimeProvider.DefaultStart, session.LastActivityAt);
        Assert.Null(session.EndedAt);
        Assert.Null(session.ExitReason);
        Assert.Null(session.WaitingReason);
        Assert.Equal(0, session.PendingApprovalCount);
        Assert.False(session.IsTerminal);
        Assert.False(session.NeedsYou);
    }

    [Fact]
    public void SessionNeedsAValidId()
    {
        Assert.Throws<ArgumentException>(() => new Session(default, "/work", "prompt", _time));
    }

    [Theory]
    [MemberData(nameof(LegalTransitions))]
    public void LegalTransitionMovesTheSessionAndRaisesOneEvent(SessionStatus from, SessionStatus to)
    {
        var session = SessionIn(from);
        if (to == SessionStatus.AwaitingApproval)
        {
            Assert.True(session.AddPendingApproval());
        }

        var raised = Record(session);
        _time.Advance(TimeSpan.FromSeconds(5));
        var exitReason = SessionStateMachineTests.FittingExitReason(from, to);

        var returned = session.TransitionTo(to, exitReason, reason: "test");

        var change = Assert.Single(raised);
        Assert.Same(returned, change);
        Assert.Equal(new SessionStatusChanged(session.Id, from, to, _time.GetUtcNow(), "test", exitReason), change);
        Assert.Equal(to, session.Status);
        Assert.Equal(_time.GetUtcNow(), session.LastActivityAt);

        // Terminal states are written out by hand so the test does not read the code under test.
        if (to is SessionStatus.Completed or SessionStatus.Stopped or SessionStatus.Failed)
        {
            Assert.Equal(_time.GetUtcNow(), session.EndedAt);
            Assert.Equal(exitReason, session.ExitReason);
        }
        else
        {
            Assert.Null(session.EndedAt);
            Assert.Null(session.ExitReason);
        }
    }

    [Theory]
    [MemberData(nameof(IllegalTransitionsFromReachableStates))]
    public void IllegalTransitionIsRejectedAndChangesNothing(SessionStatus from, SessionStatus to)
    {
        var session = SessionIn(from);
        var raised = Record(session);
        var before = Snapshot(session);
        _time.Advance(TimeSpan.FromSeconds(5));

        var exception = Assert.Throws<InvalidSessionTransitionException>(
            () => session.TransitionTo(to, AnyExitReasonFor(to)));

        Assert.Equal(from, exception.From);
        Assert.Equal(to, exception.To);
        Assert.Empty(raised);
        Assert.Equal(before, Snapshot(session));
    }

    [Theory]
    [MemberData(nameof(TerminalStatuses))]
    public void TerminalStateCannotBeLeft(SessionStatus terminal)
    {
        var session = SessionIn(terminal);
        var raised = Record(session);
        var before = Snapshot(session);

        foreach (var to in AllStatuses)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            Assert.Throws<InvalidSessionTransitionException>(() => session.TransitionTo(to, AnyExitReasonFor(to)));
        }

        Assert.Empty(raised);
        Assert.Equal(before, Snapshot(session));
        Assert.True(session.IsTerminal);
        Assert.False(session.AddPendingApproval());
        Assert.Equal(0, session.PendingApprovalCount);
    }

    [Theory]
    [MemberData(nameof(TerminalStatuses))]
    public void TerminalStateRecordsEndAndExitReason(SessionStatus terminal)
    {
        var session = SessionIn(terminal);

        // SessionIn advances the clock before each move, so the end time is the last move's time
        // and differs from the creation time and every earlier move.
        Assert.True(session.IsTerminal);
        Assert.Equal(_time.GetUtcNow(), session.EndedAt);
        Assert.NotEqual(session.CreatedAt, session.EndedAt);
        Assert.NotNull(session.ExitReason);
        Assert.Equal(terminal, SessionStateMachine.TerminalStateOf(session.ExitReason.Value));
    }

    [Fact]
    public void StopDuringStartingEndsAsFailedWithStoppedBeforeStart()
    {
        // PO decision S3 (2026-12-13), M1 design review G3: 2.9 has no Starting -> Stopping edge, and a
        // stop during Starting ends as Failed with StoppedBeforeStart.
        var session = NewSession();

        Assert.Throws<InvalidSessionTransitionException>(() => session.TransitionTo(SessionStatus.Stopping));
        var change = session.TransitionTo(SessionStatus.Failed, ExitReason.StoppedBeforeStart);

        Assert.Equal(SessionStatus.Failed, session.Status);
        Assert.Equal(ExitReason.StoppedBeforeStart, session.ExitReason);
        Assert.Equal(ExitReason.StoppedBeforeStart, change.ExitReason);
    }

    [Fact]
    public void AwaitingApprovalNeedsAPendingApproval()
    {
        var session = SessionIn(SessionStatus.Running);

        var exception = Assert.Throws<InvalidSessionTransitionException>(
            () => session.TransitionTo(SessionStatus.AwaitingApproval));

        Assert.Contains("pending approval", exception.Message, StringComparison.Ordinal);
        Assert.Equal(SessionStatus.Running, session.Status);
    }

    [Theory]
    [InlineData(SessionStatus.AwaitingApproval)]
    [InlineData(SessionStatus.AwaitingInput)]
    [InlineData(SessionStatus.Running)]
    public void StoppingCancelsPendingApprovals(SessionStatus from)
    {
        var session = SessionIn(from);
        Assert.True(session.AddPendingApproval());

        session.TransitionTo(SessionStatus.Stopping);

        Assert.Equal(0, session.PendingApprovalCount);
        Assert.False(session.NeedsYou);
        Assert.False(session.AddPendingApproval());
        Assert.False(session.ResolvePendingApproval());
        Assert.Equal(0, session.PendingApprovalCount);
    }

    [Fact]
    public void FailingCancelsPendingApprovals()
    {
        var session = SessionIn(SessionStatus.AwaitingApproval);

        session.TransitionTo(SessionStatus.Failed, ExitReason.RuntimeFailed);

        Assert.Equal(0, session.PendingApprovalCount);
        Assert.False(session.ResolvePendingApproval());
    }

    [Fact]
    public void ResolvingWithNothingPendingOnAnOpenSessionThrows()
    {
        var session = SessionIn(SessionStatus.Running);

        Assert.Throws<InvalidOperationException>(() => session.ResolvePendingApproval());
    }

    [Fact]
    public void ResolvingAnApprovalDoesNotChangeTheState()
    {
        var session = SessionIn(SessionStatus.AwaitingApproval);
        var raised = Record(session);

        Assert.True(session.ResolvePendingApproval());

        Assert.Equal(SessionStatus.AwaitingApproval, session.Status);
        Assert.Equal(0, session.PendingApprovalCount);
        Assert.Empty(raised);
    }

    [Theory]
    [InlineData(SessionStatus.Starting, null)]
    [InlineData(SessionStatus.Running, null)]
    [InlineData(SessionStatus.AwaitingApproval, WaitingReason.Approval)]
    [InlineData(SessionStatus.AwaitingInput, WaitingReason.Input)]
    [InlineData(SessionStatus.Stopping, null)]
    [InlineData(SessionStatus.Stopped, null)]
    [InlineData(SessionStatus.Completed, null)]
    [InlineData(SessionStatus.Failed, null)]
    public void WaitingReasonFollowsTheState(SessionStatus status, WaitingReason? expected)
    {
        Assert.Equal(expected, SessionIn(status).WaitingReason);
    }

    [Theory]
    [InlineData(SessionStatus.Starting, false)]
    [InlineData(SessionStatus.Running, false)]
    [InlineData(SessionStatus.AwaitingApproval, true)]
    [InlineData(SessionStatus.AwaitingInput, true)]
    [InlineData(SessionStatus.Stopping, false)]
    [InlineData(SessionStatus.Stopped, false)]
    [InlineData(SessionStatus.Completed, false)]
    [InlineData(SessionStatus.Failed, false)]
    public void NeedsYouFollowsTheStateWhenNothingIsPending(SessionStatus status, bool expected)
    {
        Assert.Equal(expected, SessionIn(status).NeedsYou);
    }

    [Theory]
    [InlineData(SessionStatus.Starting)]
    [InlineData(SessionStatus.Running)]
    [InlineData(SessionStatus.AwaitingInput)]
    public void PendingApprovalMakesTheSessionNeedYouInAnyOpenState(SessionStatus status)
    {
        // WB-012 advisory: a request that arrives while AwaitingInput (or before the state moves)
        // stays visible.
        var session = SessionIn(status);

        Assert.True(session.AddPendingApproval());

        Assert.True(session.NeedsYou);
        Assert.Equal(status, session.Status);
    }

    [Fact]
    public void RuntimeSessionIdCanBeAttachedOnce()
    {
        var session = NewSession();

        session.AttachRuntimeSession("runtime-1");

        Assert.Equal("runtime-1", session.RuntimeSessionId);
        Assert.Throws<InvalidOperationException>(() => session.AttachRuntimeSession("runtime-2"));
        Assert.Equal("runtime-1", session.RuntimeSessionId);
    }

    [Fact]
    public void RecordActivityMovesOnlyLastActivity()
    {
        var session = SessionIn(SessionStatus.Running);
        var raised = Record(session);
        _time.Advance(TimeSpan.FromMinutes(1));

        session.RecordActivity();

        Assert.Equal(_time.GetUtcNow(), session.LastActivityAt);
        Assert.Equal(SessionStatus.Running, session.Status);
        Assert.Empty(raised);
    }

    [Fact]
    public void SessionDomainTypesUseNoRuntimeOrUiTypes()
    {
        // AC: the types have no dependency on any runtime or UI package. The assembly-level rule
        // (no Avalonia, no SDK outside the adapter) is Architecture/ProjectDependencyTests; this
        // checks that the WB-019 types themselves reach only the BCL and their own namespace.
        Type[] domainTypes =
        [
            typeof(Session), typeof(SessionId), typeof(SessionStatus), typeof(SessionStateMachine),
            typeof(SessionStatusChanged), typeof(TranscriptEntry), typeof(TranscriptEntryKind),
            typeof(ProjectKind), typeof(WaitingReason), typeof(ExitReason), typeof(InvalidSessionTransitionException),
        ];
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var violations = domainTypes
            .SelectMany(type => type.GetMembers(all).SelectMany(ReferencedTypes).SelectMany(Flatten).Select(used => (type, used)))
            .Where(pair => pair.used.Namespace is { } ns
                && !ns.StartsWith("System", StringComparison.Ordinal)
                && ns != "Workbench.Core.Sessions")
            .Select(pair => $"{pair.type.Name} uses {pair.used.FullName}")
            .Distinct()
            .ToList();

        Assert.Empty(violations);
    }

    private static IEnumerable<Type> ReferencedTypes(MemberInfo member) => member switch
    {
        FieldInfo field => [field.FieldType],
        PropertyInfo property => [property.PropertyType],
        EventInfo @event => [@event.EventHandlerType!],
        MethodBase method => method.GetParameters().Select(parameter => parameter.ParameterType)
            .Concat(method is MethodInfo info ? [info.ReturnType] : []),
        _ => [],
    };

    /// <summary>The type, its element type and its generic arguments, recursively.</summary>
    private static IEnumerable<Type> Flatten(Type type)
    {
        if (type.HasElementType)
        {
            return Flatten(type.GetElementType()!);
        }

        return type.IsGenericType
            ? type.GetGenericArguments().SelectMany(Flatten).Prepend(type)
            : [type];
    }

    private static ExitReason? AnyExitReasonFor(SessionStatus to) => to switch
    {
        SessionStatus.Completed => ExitReason.Completed,
        SessionStatus.Stopped => ExitReason.StoppedByUser,
        SessionStatus.Failed => ExitReason.RuntimeFailed,
        _ => null,
    };

    private static List<SessionStatusChanged> Record(Session session)
    {
        var raised = new List<SessionStatusChanged>();
        session.StatusChanged += (_, change) => raised.Add(change);
        return raised;
    }

    private static object Snapshot(Session session) => (
        session.Status,
        session.LastActivityAt,
        session.EndedAt,
        session.ExitReason,
        session.PendingApprovalCount);

    private Session NewSession() => new(SessionId.New(), "/work/project", "Fix the build", _time);

    /// <summary>
    /// A new session driven along legal edges into <paramref name="status"/>, with the clock
    /// advanced one second before each move.
    /// </summary>
    private Session SessionIn(SessionStatus status)
    {
        var session = NewSession();

        void Move(SessionStatus to, ExitReason? exitReason = null)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            session.TransitionTo(to, exitReason);
        }

        switch (status)
        {
            case SessionStatus.Starting:
                break;
            case SessionStatus.Running:
                Move(SessionStatus.Running);
                break;
            case SessionStatus.AwaitingApproval:
                Move(SessionStatus.Running);
                session.AddPendingApproval();
                Move(SessionStatus.AwaitingApproval);
                break;
            case SessionStatus.AwaitingInput:
                Move(SessionStatus.Running);
                Move(SessionStatus.AwaitingInput);
                break;
            case SessionStatus.Stopping:
                Move(SessionStatus.Running);
                Move(SessionStatus.Stopping);
                break;
            case SessionStatus.Stopped:
                Move(SessionStatus.Running);
                Move(SessionStatus.Stopping);
                Move(SessionStatus.Stopped, ExitReason.StoppedByUser);
                break;
            case SessionStatus.Completed:
                Move(SessionStatus.Running);
                Move(SessionStatus.Completed, ExitReason.Completed);
                break;
            case SessionStatus.Failed:
                Move(SessionStatus.Running);
                Move(SessionStatus.Failed, ExitReason.RuntimeFailed);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }

        Assert.Equal(status, session.Status);
        return session;
    }
}

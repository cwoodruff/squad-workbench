using Workbench.Core.Sessions;
using Workbench.Tests.Fakes;

namespace Workbench.Tests.Sessions;

/// <summary>
/// WB-019: the session state machine is exactly the edge set of spec 2.9. Every legal transition
/// is accepted, every other pair of states is rejected, terminal states cannot be left, and exit
/// reasons fit the state they end.
/// </summary>
public sealed class SessionStateMachineTests
{
    private static readonly SessionStatus[] AllStatuses = Enum.GetValues<SessionStatus>();

    private static readonly SessionStatus[] Terminal =
        [SessionStatus.Completed, SessionStatus.Stopped, SessionStatus.Failed];

    /// <summary>The 2.9 diagram, written out by hand so the test does not read the code under test.</summary>
    private static readonly (SessionStatus From, SessionStatus To)[] SpecEdges =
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

    public static TheoryData<SessionStatus, SessionStatus> LegalTransitions
    {
        get
        {
            var data = new TheoryData<SessionStatus, SessionStatus>();
            foreach (var (from, to) in SpecEdges)
            {
                data.Add(from, to);
            }

            return data;
        }
    }

    public static TheoryData<SessionStatus, SessionStatus> IllegalTransitions
    {
        get
        {
            var data = new TheoryData<SessionStatus, SessionStatus>();
            foreach (var from in AllStatuses)
            {
                foreach (var to in AllStatuses)
                {
                    if (!SpecEdges.Contains((from, to)))
                    {
                        data.Add(from, to);
                    }
                }
            }

            return data;
        }
    }

    public static TheoryData<SessionStatus> TerminalStatuses => [.. Terminal];

    /// <summary>The exit reason that fits an edge into a terminal state, or null for any other edge.</summary>
    internal static ExitReason? FittingExitReason(SessionStatus from, SessionStatus to) => to switch
    {
        SessionStatus.Completed => ExitReason.Completed,
        SessionStatus.Stopped => ExitReason.StoppedByUser,
        SessionStatus.Failed => from == SessionStatus.Starting ? ExitReason.StartFailed : ExitReason.RuntimeFailed,
        _ => null,
    };

    /// <summary>An exit reason that fits the target state, so only the edge itself can be wrong.</summary>
    private static ExitReason? AnyExitReasonFor(SessionStatus to) => to switch
    {
        SessionStatus.Completed => ExitReason.Completed,
        SessionStatus.Stopped => ExitReason.StoppedByUser,
        SessionStatus.Failed => ExitReason.RuntimeFailed,
        _ => null,
    };

    [Fact]
    public void EdgeSetIsExactlyTheSpecDiagram()
    {
        Assert.Equal(
            SpecEdges.Order().ToArray(),
            SessionStateMachine.Edges.Order().ToArray());
    }

    [Fact]
    public void EdgeSetEqualsTheFakeTrackersEdgeSet()
    {
        // The WB-013 test-side tracker holds its own copy of the 2.9 edges; the two must not drift.
        var mismatches = AllStatuses
            .SelectMany(from => AllStatuses.Select(to => (From: from, To: to)))
            .Where(pair => SessionStateMachine.CanMove(pair.From, pair.To) != SessionStateTracker.IsEdge(pair.From, pair.To))
            .Select(pair => $"{pair.From} -> {pair.To}")
            .ToList();

        Assert.Empty(mismatches);
    }

    [Theory]
    [MemberData(nameof(LegalTransitions))]
    public void LegalTransitionIsAccepted(SessionStatus from, SessionStatus to)
    {
        Assert.True(SessionStateMachine.CanMove(from, to));
        Assert.Equal(to, SessionStateMachine.Move(from, to, FittingExitReason(from, to)));
    }

    [Theory]
    [MemberData(nameof(IllegalTransitions))]
    public void IllegalTransitionIsRejected(SessionStatus from, SessionStatus to)
    {
        Assert.False(SessionStateMachine.CanMove(from, to));

        var exception = Assert.Throws<InvalidSessionTransitionException>(
            () => SessionStateMachine.Move(from, to, AnyExitReasonFor(to)));

        Assert.Equal(from, exception.From);
        Assert.Equal(to, exception.To);
        Assert.Contains(from.ToString(), exception.Message, StringComparison.Ordinal);
        Assert.Contains(to.ToString(), exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(TerminalStatuses))]
    public void TerminalStateHasNoOutgoingEdge(SessionStatus terminal)
    {
        Assert.True(SessionStateMachine.IsTerminal(terminal));
        Assert.DoesNotContain(SessionStateMachine.Edges, edge => edge.From == terminal);

        foreach (var to in AllStatuses)
        {
            var exception = Assert.Throws<InvalidSessionTransitionException>(
                () => SessionStateMachine.Move(terminal, to, AnyExitReasonFor(to)));
            Assert.Contains("terminal", exception.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OnlyCompletedStoppedAndFailedAreTerminal()
    {
        Assert.Equal(Terminal.Order(), AllStatuses.Where(SessionStateMachine.IsTerminal).Order());
    }

    [Fact]
    public void EveryNonTerminalStateHasAWayOut()
    {
        foreach (var status in AllStatuses.Where(status => !SessionStateMachine.IsTerminal(status)))
        {
            Assert.Contains(SessionStateMachine.Edges, edge => edge.From == status);
        }
    }

    [Fact]
    public void StartingCannotMoveToStopping()
    {
        // PO decision S3 (2026-12-13), M1 design review G3: 2.9 has no Starting -> Stopping edge.
        Assert.False(SessionStateMachine.CanMove(SessionStatus.Starting, SessionStatus.Stopping));
    }

    [Fact]
    public void StopDuringStartingEndsAsFailedWithStoppedBeforeStart()
    {
        Assert.Equal(
            SessionStatus.Failed,
            SessionStateMachine.Move(SessionStatus.Starting, SessionStatus.Failed, ExitReason.StoppedBeforeStart));
    }

    [Theory]
    [InlineData(SessionStatus.Running, SessionStatus.Failed, ExitReason.StoppedBeforeStart)]
    [InlineData(SessionStatus.Running, SessionStatus.Failed, ExitReason.StartFailed)]
    [InlineData(SessionStatus.AwaitingInput, SessionStatus.Failed, ExitReason.StoppedBeforeStart)]
    [InlineData(SessionStatus.Starting, SessionStatus.Failed, ExitReason.RuntimeFailed)]
    [InlineData(SessionStatus.Running, SessionStatus.Completed, ExitReason.RuntimeFailed)]
    [InlineData(SessionStatus.Running, SessionStatus.Completed, ExitReason.StoppedByUser)]
    [InlineData(SessionStatus.Stopping, SessionStatus.Stopped, ExitReason.Completed)]
    [InlineData(SessionStatus.Stopping, SessionStatus.Stopped, ExitReason.StoppedBeforeStart)]
    [InlineData(SessionStatus.Running, SessionStatus.Failed, ExitReason.Completed)]
    public void ExitReasonThatDoesNotFitTheMoveIsRejected(SessionStatus from, SessionStatus to, ExitReason exitReason)
    {
        Assert.True(SessionStateMachine.CanMove(from, to));
        Assert.Throws<InvalidSessionTransitionException>(() => SessionStateMachine.Move(from, to, exitReason));
    }

    [Theory]
    [MemberData(nameof(TerminalStatuses))]
    public void TerminalMoveWithoutExitReasonIsRejected(SessionStatus terminal)
    {
        var from = SpecEdges.First(edge => edge.To == terminal).From;

        Assert.Throws<InvalidSessionTransitionException>(() => SessionStateMachine.Move(from, terminal));
    }

    [Fact]
    public void NonTerminalMoveWithExitReasonIsRejected()
    {
        Assert.Throws<InvalidSessionTransitionException>(
            () => SessionStateMachine.Move(SessionStatus.Starting, SessionStatus.Running, ExitReason.Completed));
    }

    [Fact]
    public void EveryExitReasonBelongsToATerminalState()
    {
        foreach (var exitReason in Enum.GetValues<ExitReason>())
        {
            Assert.Contains(SessionStateMachine.TerminalStateOf(exitReason), Terminal);
        }
    }
}

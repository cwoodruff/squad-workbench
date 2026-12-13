using Workbench.Core.Runtime;
using Workbench.Core.Sessions;

namespace Workbench.Tests.Runtime;

/// <summary>
/// WB-012 acceptance criterion: every runtime event maps to a transcript entry kind or a state
/// change in spec 2.9, and only the unmapped event maps to neither (ADR-0004).
/// </summary>
public sealed class RuntimeEventMapTests
{
    private static readonly HashSet<Type> ConcreteEventTypes = typeof(RuntimeEvent).Assembly.GetTypes()
        .Where(type => type.IsSubclassOf(typeof(RuntimeEvent)) && !type.IsAbstract)
        .ToHashSet();

    [Fact]
    public void EveryConcreteRuntimeEventTypeIsInTheMap()
    {
        var unmapped = ConcreteEventTypes.Where(type => !RuntimeEventMap.Effects.ContainsKey(type)).Select(type => type.Name);
        var stale = RuntimeEventMap.Effects.Keys.Where(type => !ConcreteEventTypes.Contains(type)).Select(type => type.Name);

        Assert.Empty(unmapped);
        Assert.Empty(stale);
    }

    [Fact]
    public void TheHierarchyCoversTheEventsTheIssueLists()
    {
        Type[] required =
        [
            typeof(AssistantText), typeof(ToolCallStarted), typeof(ToolCallFinished), typeof(PermissionRequested),
            typeof(AwaitingInput), typeof(MemberDispatchStarted), typeof(MemberDispatchFinished),
            typeof(SessionCompleted), typeof(SessionFailed), typeof(UnmappedRuntimeEvent),
        ];

        Assert.All(required, type => Assert.Contains(type, ConcreteEventTypes));
    }

    [Fact]
    public void OnlyTheUnmappedEventMapsToNothing()
    {
        var logOnly = RuntimeEventMap.Effects.Where(pair => pair.Value.IsLogOnly).Select(pair => pair.Key).ToList();

        Assert.Equal([typeof(UnmappedRuntimeEvent)], logOnly);
    }

    [Fact]
    public void EventsNeverMoveASessionIntoAHostDrivenState()
    {
        // Starting, Stopping and Stopped follow from the host's own calls (2.9), never from the runtime.
        SessionStatus[] hostDriven = [SessionStatus.Starting, SessionStatus.Stopping, SessionStatus.Stopped];

        var violations = RuntimeEventMap.Effects
            .Where(pair => pair.Value.Status is { } status && hostDriven.Contains(status))
            .Select(pair => pair.Key.Name);

        Assert.Empty(violations);
    }

    [Theory]
    [InlineData(typeof(PermissionRequested), SessionStatus.AwaitingApproval)]
    [InlineData(typeof(AwaitingInput), SessionStatus.AwaitingInput)]
    [InlineData(typeof(SessionCompleted), SessionStatus.Completed)]
    [InlineData(typeof(SessionFailed), SessionStatus.Failed)]
    public void StateChangingEventsMoveToTheir29State(Type eventType, SessionStatus expected)
    {
        Assert.Equal(expected, RuntimeEventMap.Effects[eventType].Status);
    }

    [Fact]
    public void EveryEntryKindButUserComesFromTheRuntime()
    {
        // The host records the user's own input when it sends it; a runtime event never creates a user entry.
        var produced = RuntimeEventMap.Effects.Values.Select(effect => effect.Entry).OfType<TranscriptEntryKind>().ToHashSet();
        var expected = Enum.GetValues<TranscriptEntryKind>().Where(kind => kind != TranscriptEntryKind.User).ToHashSet();

        Assert.Equal(expected, produced);
    }
}

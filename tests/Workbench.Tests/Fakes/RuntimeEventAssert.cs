using Workbench.Core.Approvals;
using Workbench.Core.Runtime;

namespace Workbench.Tests.Fakes;

/// <summary>
/// Assertions on the order of runtime events (WB-013): the ordering and termination rules of
/// <see cref="IRuntimeSession"/>, and comparison against an expected order.
/// </summary>
internal static class RuntimeEventAssert
{
    /// <summary>
    /// A short name for an event: its type, with the detail that tells outcomes apart.
    /// <c>PermissionResolved:Allowed</c>, <c>ToolCallFinished:Failed</c>,
    /// <c>AssistantText:Partial</c>, <c>SessionNotice:Started</c>.
    /// </summary>
    public static string Describe(RuntimeEvent runtimeEvent)
    {
        ArgumentNullException.ThrowIfNull(runtimeEvent);

        return runtimeEvent switch
        {
            AssistantText text => text.IsFinal ? "AssistantText" : "AssistantText:Partial",
            ToolCallFinished finished => finished.Succeeded ? "ToolCallFinished:Succeeded" : "ToolCallFinished:Failed",
            PermissionResolved resolved => $"PermissionResolved:{resolved.Outcome}",
            MemberDispatchFinished dispatch => $"MemberDispatchFinished:{dispatch.Outcome}",
            SessionNotice notice => $"SessionNotice:{notice.Kind}",
            _ => runtimeEvent.GetType().Name,
        };
    }

    /// <summary>Fails unless the events, described, are exactly <paramref name="expected"/> in order.</summary>
    public static void InOrder(IEnumerable<RuntimeEvent> events, params IEnumerable<string> expected)
    {
        Assert.Equal(expected, events.Select(Describe));
    }

    /// <summary>Fails with every broken rule when the events break the contract's ordering rules.</summary>
    public static void FollowsContract(IReadOnlyList<RuntimeEvent> events)
    {
        var violations = ContractViolations(events);
        Assert.True(violations.Count == 0, "The events break the IRuntimeSession contract: " + string.Join("; ", violations));
    }

    /// <summary>
    /// The ordering and termination rules of <see cref="IRuntimeSession"/> that a finished event
    /// sequence breaks:
    /// sequence numbers 1, 2, 3 with no gap; a tool call or dispatch finishes only after it
    /// started; every <see cref="PermissionRequested"/> has exactly one
    /// <see cref="PermissionResolved"/> after it, never Pending, and none without a request; at
    /// most one terminal event, and it is last.
    /// </summary>
    public static List<string> ContractViolations(IReadOnlyList<RuntimeEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);

        var violations = new List<string>();
        var startedTools = new HashSet<string>(StringComparer.Ordinal);
        var startedDispatches = new HashSet<string>(StringComparer.Ordinal);
        var requested = new HashSet<ApprovalId>();
        var resolved = new HashSet<ApprovalId>();
        var terminals = 0;

        for (var index = 0; index < events.Count; index++)
        {
            var runtimeEvent = events[index];
            var at = $"#{index + 1} {Describe(runtimeEvent)}";

            if (runtimeEvent.Sequence != index + 1)
            {
                violations.Add($"{at}: sequence {runtimeEvent.Sequence}, expected {index + 1}");
            }

            if (terminals > 0)
            {
                violations.Add($"{at}: comes after the terminal event");
            }

            switch (runtimeEvent)
            {
                case ToolCallStarted started:
                    startedTools.Add(started.ToolCallId);
                    break;
                case ToolCallFinished finished when !startedTools.Contains(finished.ToolCallId):
                    violations.Add($"{at}: tool call {finished.ToolCallId} finished before it started");
                    break;
                case MemberDispatchStarted started:
                    startedDispatches.Add(started.ToolCallId);
                    break;
                case MemberDispatchFinished finished when !startedDispatches.Contains(finished.ToolCallId):
                    violations.Add($"{at}: dispatch {finished.ToolCallId} finished before it started");
                    break;
                case PermissionRequested request:
                    if (!request.ApprovalId.IsValid || !requested.Add(request.ApprovalId))
                    {
                        violations.Add($"{at}: approval id {request.ApprovalId} is invalid or repeated");
                    }

                    break;
                case PermissionResolved outcome:
                    if (!requested.Contains(outcome.ApprovalId))
                    {
                        violations.Add($"{at}: approval {outcome.ApprovalId} resolved without a request before it");
                    }

                    if (!resolved.Add(outcome.ApprovalId))
                    {
                        violations.Add($"{at}: approval {outcome.ApprovalId} resolved twice");
                    }

                    if (outcome.Outcome == ApprovalState.Pending)
                    {
                        violations.Add($"{at}: resolved as Pending");
                    }

                    break;
                case SessionCompleted or SessionFailed:
                    terminals++;
                    break;
            }
        }

        violations.AddRange(requested.Except(resolved).Select(id => $"approval {id} was requested and never resolved"));
        return violations;
    }
}

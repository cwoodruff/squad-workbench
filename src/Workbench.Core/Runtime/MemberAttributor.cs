namespace Workbench.Core.Runtime;

/// <summary>Who an approval's tool call belongs to, as far as the events seen so far say.</summary>
public enum ApprovalMemberKind
{
    /// <summary>The tool call, or its owner, has not been seen. Show "unknown member".</summary>
    Unknown = 0,

    /// <summary>A tool call of the coordinator (no dispatch owns it).</summary>
    Coordinator = 1,

    /// <summary>A tool call inside a member dispatch.</summary>
    Member = 2,
}

/// <summary>
/// The team member an approval is attributed to.
/// </summary>
/// <param name="Kind">The kind of attribution.</param>
/// <param name="AgentId">The runtime's id of the dispatch, for <see cref="ApprovalMemberKind.Member"/>.</param>
/// <param name="Name">
/// The member name the runtime gave the dispatch, or null until it is known. The model supplies it:
/// untrusted text (SEC-10). A <see cref="ApprovalMemberKind.Member"/> with no name is shown as an
/// unknown member.
/// </param>
public sealed record ApprovalMember(ApprovalMemberKind Kind, string? AgentId, string? Name)
{
    /// <summary>Not known (yet).</summary>
    public static ApprovalMember Unknown { get; } = new(ApprovalMemberKind.Unknown, null, null);

    /// <summary>The coordinator.</summary>
    public static ApprovalMember Coordinator { get; } = new(ApprovalMemberKind.Coordinator, null, null);

    /// <summary>True when a person can be named: the coordinator, or a member with a name.</summary>
    public bool IsKnown => Kind == ApprovalMemberKind.Coordinator || (Kind == ApprovalMemberKind.Member && !string.IsNullOrWhiteSpace(Name));
}

/// <summary>
/// Attributes an approval to a team member from the runtime event stream (WB-036, spec 5.2,
/// ADR-0004 <c>MemberAttribution</c>). The runtime reports the root session for every member's
/// request, so the only link is the tool call: the approval's tool call id is the id of a
/// <see cref="ToolCallStarted"/> whose <see cref="RuntimeEvent.Member"/> carries the dispatch's
/// <c>agentId</c>, and a <see cref="MemberDispatchStarted"/> from the same <c>agentId</c> names the
/// member. Until those events have been seen the answer is <see cref="ApprovalMember.Unknown"/>.
/// </summary>
/// <remarks>
/// Feed it every event of one session, in order (<see cref="Observe"/>). Thread-safe. The tables are
/// bounded: the oldest entries are dropped first, and a dropped entry reads as unknown, never as
/// another member.
/// </remarks>
public sealed class MemberAttributor
{
    private const int Capacity = 4096;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _toolCallOwners = new(StringComparer.Ordinal);
    private readonly Queue<string> _toolCallOrder = new();
    private readonly Dictionary<string, string?> _names = new(StringComparer.Ordinal);
    private readonly Queue<string> _nameOrder = new();

    /// <summary>Records what an event says about who owns a tool call or what a dispatch is called.</summary>
    public void Observe(RuntimeEvent runtimeEvent)
    {
        ArgumentNullException.ThrowIfNull(runtimeEvent);

        lock (_gate)
        {
            switch (runtimeEvent)
            {
                case ToolCallStarted started:
                    Remember(_toolCallOwners, _toolCallOrder, started.ToolCallId, runtimeEvent.Member?.AgentId);
                    break;
                case MemberDispatchStarted dispatch when runtimeEvent.Member is { } owner:
                    Remember(_names, _nameOrder, owner.AgentId, dispatch.Dispatched.Name);
                    break;
            }
        }
    }

    /// <summary>
    /// The member a tool call belongs to. Unknown for a null or unseen tool call id. One tool call
    /// id can raise several approvals, and all of them belong to the same member.
    /// </summary>
    public ApprovalMember MemberOf(string? toolCallId)
    {
        if (toolCallId is null)
        {
            return ApprovalMember.Unknown;
        }

        lock (_gate)
        {
            if (!_toolCallOwners.TryGetValue(toolCallId, out var agentId))
            {
                return ApprovalMember.Unknown;
            }

            if (agentId is null)
            {
                return ApprovalMember.Coordinator;
            }

            return new ApprovalMember(ApprovalMemberKind.Member, agentId, _names.GetValueOrDefault(agentId));
        }
    }

    /// <summary>
    /// The name a <see cref="MemberDispatchStarted"/> gave a dispatch's agent id, or null when that start
    /// has not been seen, gave no name, or was dropped from the bounded table (WB-058). Untrusted text.
    /// </summary>
    public string? NameOf(string? agentId)
    {
        if (agentId is null)
        {
            return null;
        }

        lock (_gate)
        {
            return _names.GetValueOrDefault(agentId);
        }
    }

    private static void Remember(Dictionary<string, string?> table, Queue<string> order, string key, string? value)
    {
        if (!table.ContainsKey(key))
        {
            order.Enqueue(key);
            if (order.Count > Capacity)
            {
                table.Remove(order.Dequeue());
            }
        }

        table[key] = value;
    }
}

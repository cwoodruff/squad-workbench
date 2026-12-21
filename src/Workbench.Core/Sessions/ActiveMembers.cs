namespace Workbench.Core.Sessions;

/// <summary>One member that is working now, as the transcript's dispatch entries say (WB-058).</summary>
/// <param name="ToolCallId">The dispatch's tool call id: the key that pairs its start with its end.</param>
/// <param name="MemberName">The model-supplied member name, or null. Untrusted text (SEC-10).</param>
/// <param name="Task">What the member was asked to do, or null. Untrusted text (SEC-10).</param>
/// <param name="Since">When the dispatch started.</param>
public sealed record ActiveMember(string ToolCallId, string? MemberName, string? Task, DateTimeOffset Since);

/// <summary>
/// Which team members are working, built from a session's transcript entries in sequence order
/// (WB-058, FR-19). A dispatch entry that starts a member adds it; the entry that ends the same
/// dispatch (same tool call id) removes it, and so does the result of the tool call that made the
/// dispatch (same tool call id), in case the dispatch's own end never arrives. Every other entry is
/// ignored.
/// </summary>
/// <remarks>
/// Fail closed: a dispatch entry without a tool call id cannot be paired with its end, so it is never
/// shown as working. An end whose start was not seen removes nothing. Past <see cref="Capacity"/>
/// working members, further starts are not tracked and <see cref="Overflowed"/> says so, so the list
/// never claims to be complete when it is not. Not thread-safe: one owner feeds it.
/// </remarks>
public sealed class ActiveMembers
{
    /// <summary>The most members tracked at once.</summary>
    public const int Capacity = 256;

    private readonly List<ActiveMember> _working = [];

    /// <summary>The members working now, oldest dispatch first.</summary>
    public IReadOnlyList<ActiveMember> Working => _working;

    /// <summary>True once a start was not tracked because <see cref="Capacity"/> members were already working.</summary>
    public bool Overflowed { get; private set; }

    /// <summary>Applies one entry. Returns true when <see cref="Working"/> or <see cref="Overflowed"/> changed.</summary>
    public bool Apply(TranscriptEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (entry.ToolCallId is not { } toolCallId)
        {
            return false;
        }

        var index = _working.FindIndex(member => string.Equals(member.ToolCallId, toolCallId, StringComparison.Ordinal));
        if (entry.Kind == TranscriptEntryKind.ToolResult)
        {
            // The dispatching call's own result (Spike B: the task call's tool.execution_complete)
            // also ends the dispatch, so a lost dispatch end cannot leave the member working.
            return index >= 0 && RemoveAt(index);
        }

        if (entry is not { Kind: TranscriptEntryKind.MemberDispatch, Dispatch: { } dispatch })
        {
            return false;
        }

        if (dispatch.Phase != TranscriptDispatchPhase.Started)
        {
            return index >= 0 && RemoveAt(index);
        }

        var member = new ActiveMember(toolCallId, dispatch.MemberName, dispatch.Task, entry.Time);
        if (index >= 0)
        {
            _working[index] = member;
            return true;
        }

        if (_working.Count >= Capacity)
        {
            var changed = !Overflowed;
            Overflowed = true;
            return changed;
        }

        _working.Add(member);
        return true;
    }

    private bool RemoveAt(int index)
    {
        _working.RemoveAt(index);
        return true;
    }

    /// <summary>Forgets everyone, for a session that has ended: nobody works in it any more.</summary>
    public bool Clear()
    {
        var changed = _working.Count > 0 || Overflowed;
        _working.Clear();
        Overflowed = false;
        return changed;
    }
}

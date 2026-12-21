namespace Workbench.Core.Sessions;

/// <summary>
/// One entry in a session's transcript (spec 2.9): sequence number, time, kind, text, optional
/// member name and optional tool call id. WB-025 builds entries from runtime events; this type is
/// only the vocabulary. <see cref="Text"/> can be replaced with <c>with</c>, so a streamed entry
/// keeps its sequence number when its final text arrives.
/// </summary>
public sealed record TranscriptEntry
{
    /// <param name="sequence">The entry's position in its session's transcript, from 0.</param>
    /// <param name="time">When the entry was made.</param>
    /// <param name="kind">What the entry records.</param>
    /// <param name="text">The entry's text. It may be empty, never null.</param>
    /// <param name="memberName">
    /// The Squad member the entry belongs to, or null for the coordinator. The model supplies the
    /// name (ADR-0004), so it is untrusted text: the recorder redacts and bounds it like entry text
    /// before it is stored or journaled, and a view shows it only with the "reported by the agent"
    /// label and escaped (<c>ApprovalText.ReportedName</c>, SEC-10).
    /// </param>
    /// <param name="toolCallId">The tool call the entry belongs to, or null.</param>
    public TranscriptEntry(
        long sequence,
        DateTimeOffset time,
        TranscriptEntryKind kind,
        string text,
        string? memberName = null,
        string? toolCallId = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a transcript entry kind of spec 2.9.");
        }

        Sequence = sequence;
        Time = time;
        Kind = kind;
        Text = text;
        MemberName = memberName;
        ToolCallId = toolCallId;
    }

    public long Sequence { get; }

    public DateTimeOffset Time { get; }

    public TranscriptEntryKind Kind { get; }

    public string Text
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    public string? MemberName { get; }

    public string? ToolCallId { get; }

    /// <summary>
    /// For a <see cref="TranscriptEntryKind.MemberDispatch"/> entry, the dispatch it starts or ends, as
    /// the runtime reported it; null for every other entry and for a runtime with no member
    /// attribution. It is not journaled: it drives the live "who is working" strip only (WB-058).
    /// </summary>
    public TranscriptDispatch? Dispatch { get; init; }
}

/// <summary>Whether a dispatch entry starts a member's work or ends it (WB-058).</summary>
public enum TranscriptDispatchPhase
{
    /// <summary>The member started working.</summary>
    Started = 0,

    /// <summary>The member stopped working. Says nothing about whether its work succeeded.</summary>
    Finished = 1,

    /// <summary>The runtime reports that the member failed.</summary>
    Failed = 2,
}

/// <summary>
/// The structured side of a dispatch entry (WB-058). The dispatch is identified by the entry's
/// <see cref="TranscriptEntry.ToolCallId"/>, which the runtime reports on both the start and the end.
/// </summary>
/// <param name="Phase">Start or end.</param>
/// <param name="MemberName">
/// The dispatched member's name, or null when the runtime gave none. Model-supplied, untrusted text
/// (SEC-10): show it only labelled and escaped.
/// </param>
/// <param name="Task">What the member was asked to do, or null. Untrusted text (SEC-10).</param>
public sealed record TranscriptDispatch(TranscriptDispatchPhase Phase, string? MemberName, string? Task);

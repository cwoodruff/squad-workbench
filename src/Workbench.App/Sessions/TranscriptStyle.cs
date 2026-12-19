using Avalonia.Media;
using Avalonia.Media.Immutable;
using Workbench.Core.Approvals;
using Workbench.Core.Sessions;

namespace Workbench.App.Sessions;

/// <summary>How a transcript entry looks by kind (WB-033). The label says the kind in words, so colour is never the only cue.</summary>
internal static class TranscriptStyle
{
    private static readonly IBrush UserBrush = new ImmutableSolidColorBrush(Color.Parse("#1F6FEB"));
    private static readonly IBrush ToolBrush = new ImmutableSolidColorBrush(Color.Parse("#8250DF"));
    private static readonly IBrush SystemBrush = new ImmutableSolidColorBrush(Color.Parse("#6E7781"));
    private static readonly IBrush DispatchBrush = new ImmutableSolidColorBrush(Color.Parse("#BF8700"));

    public static string Label(TranscriptEntry entry) => entry.Kind switch
    {
        TranscriptEntryKind.User => "You",
        TranscriptEntryKind.Assistant => "Assistant",
        TranscriptEntryKind.ToolCall => "Tool call",
        TranscriptEntryKind.ToolResult => "Tool result",
        TranscriptEntryKind.System => "System",
        TranscriptEntryKind.MemberDispatch => "Dispatch",
        _ => entry.Kind.ToString(),
    };

    /// <summary>
    /// The member an entry is attributed to, or null when it has none (the coordinator). The model
    /// supplies the name (ADR-0004), so it is shown with the "reported by the agent" words and
    /// escaped (SEC-10, #196). It never goes in the narrow, trimmed label column.
    /// </summary>
    public static string? Attribution(TranscriptEntry entry) =>
        string.IsNullOrWhiteSpace(entry.MemberName) ? null : ApprovalText.ReportedName(entry.MemberName);

    /// <summary>
    /// What a screen reader says for a row: the label, the attribution when there is one, then the
    /// text. Without it the row's name falls back to the entry's <c>ToString</c>, which would read
    /// out the member name without its label (SEC-10, #196).
    /// </summary>
    public static string AccessibleName(TranscriptEntry entry) =>
        Attribution(entry) is { } attribution
            ? $"{Label(entry)}. {attribution}. {entry.Text}"
            : $"{Label(entry)}. {entry.Text}";

    /// <summary>The label colour; null keeps the theme's text colour.</summary>
    public static IBrush? Foreground(TranscriptEntry entry) => entry.Kind switch
    {
        TranscriptEntryKind.User => UserBrush,
        TranscriptEntryKind.ToolCall or TranscriptEntryKind.ToolResult => ToolBrush,
        TranscriptEntryKind.System => SystemBrush,
        TranscriptEntryKind.MemberDispatch => DispatchBrush,
        _ => null,
    };

    /// <summary>Tool traffic reads as code.</summary>
    public static bool IsMonospace(TranscriptEntry entry) =>
        entry.Kind is TranscriptEntryKind.ToolCall or TranscriptEntryKind.ToolResult;
}

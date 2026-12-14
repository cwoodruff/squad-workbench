using Avalonia.Media;
using Avalonia.Media.Immutable;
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
        TranscriptEntryKind.MemberDispatch => string.IsNullOrEmpty(entry.MemberName) ? "Dispatch" : "Dispatch: " + entry.MemberName,
        _ => entry.Kind.ToString(),
    };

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

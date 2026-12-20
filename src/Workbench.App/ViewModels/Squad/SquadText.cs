using Workbench.Core.Approvals;

namespace Workbench.App.ViewModels.Squad;

/// <summary>
/// Untrusted text as the Squad tab shows it: the raw text cut on a code-point boundary, then escaped
/// (SEC-10, spec 2.11), with the cut marker kept apart as app text so the view can style it differently.
/// </summary>
/// <param name="Text">The escaped text.</param>
/// <param name="CutMarker">The app's words for what was cut, or null when nothing was.</param>
internal sealed record ShownText(string Text, string? CutMarker)
{
    /// <summary>The text and the cut marker in one string, for a screen reader's name.</summary>
    public string Spoken => CutMarker is null ? Text : Text + " " + CutMarker;
}

/// <summary>One line of a Squad document as the tab shows it: escaped, never parsed as markup (SEC-10).</summary>
internal sealed record SquadDocumentLine(string Text);

/// <summary>Display helpers for the Squad tab (WB-056, SEC-10).</summary>
internal static class SquadText
{
    /// <summary>The most raw characters of a member name shown (Bishop, #229 advisory: names are capped).</summary>
    public const int NameLimit = 120;

    /// <summary>The most raw characters of a role, an authority or a list of routing hints shown.</summary>
    public const int DetailLimit = 300;

    /// <summary>Raw code units per document line chunk; escaping can make a chunk at most eight times longer.</summary>
    public const int ChunkLength = 2000;

    /// <summary><paramref name="text"/> cut to <paramref name="max"/> raw characters before it is escaped (spec 2.11).</summary>
    public static ShownText Show(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        var (shown, hidden) = ApprovalText.Shorten(text, max);
        return new ShownText(shown, hidden == 0 ? null : ApprovalText.CutMarker(hidden));
    }

    /// <summary>
    /// Splits a document into display lines. A line feed (or a carriage return and line feed) ends a
    /// line; every other control, bidirectional, invisible or space-like character, a lone carriage
    /// return included, is shown as a visible escape. A long line is split into chunks on code-point
    /// boundaries before escaping, so no escape is split and a large document can be shown by a
    /// virtualizing list without blocking the UI.
    /// </summary>
    public static IReadOnlyList<SquadDocumentLine> Lines(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lines = new List<SquadDocumentLine>();
        var start = 0;
        while (start <= content.Length)
        {
            var feed = content.IndexOf('\n', start);
            var end = feed < 0 ? content.Length : feed;
            var lineEnd = feed >= 0 && end > start && content[end - 1] == '\r' ? end - 1 : end;
            AddLine(lines, content[start..lineEnd]);
            if (feed < 0)
            {
                break;
            }

            start = feed + 1;
            if (start == content.Length)
            {
                // A final line feed ends the last line; it does not start an empty one.
                break;
            }
        }

        return lines;
    }

    private static void AddLine(List<SquadDocumentLine> lines, string line)
    {
        if (line.Length == 0)
        {
            lines.Add(new SquadDocumentLine(string.Empty));
            return;
        }

        var position = 0;
        while (position < line.Length)
        {
            var end = Math.Min(position + ChunkLength, line.Length);
            if (end < line.Length && char.IsHighSurrogate(line[end - 1]) && char.IsLowSurrogate(line[end]))
            {
                end--;
            }

            lines.Add(new SquadDocumentLine(ApprovalText.MakeVisiblePart(line, position, end)));
            position = end;
        }
    }
}

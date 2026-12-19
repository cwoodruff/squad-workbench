using System.Globalization;
using Workbench.Core.Approvals;

namespace Workbench.App.Approvals;

/// <summary>One line of a payload as the card shows it.</summary>
internal abstract record ApprovalPayloadLine(string Text);

/// <summary>Payload text from the runtime: escaped under SEC-10, shown in monospace.</summary>
internal sealed record ApprovalPayloadChunk(string Text) : ApprovalPayloadLine(Text);

/// <summary>The app's own words between payload text (which file edit follows, an empty file). Styled apart from it.</summary>
internal sealed record ApprovalPayloadNote(string Text) : ApprovalPayloadLine(Text);

/// <summary>
/// Splits a payload into lines for the card (spec 2.11). The raw text is cut on code-point boundaries
/// before it is escaped, never after, so no escape is split and the chunks put back together read as
/// the escaped whole. Long text is split into chunks so a payload at the ceiling, at its worst after
/// escaping, can be shown by a virtualizing list without blocking the UI (T-A8).
/// </summary>
internal static class ApprovalPayloadLines
{
    /// <summary>Raw code units per chunk. Escaping can make a chunk at most eight times longer.</summary>
    public const int ChunkLength = 2000;

    /// <summary>
    /// The lines that show at most <paramref name="budget"/> raw code units of the payload, and how many
    /// raw code units that is.
    /// </summary>
    public static (IReadOnlyList<ApprovalPayloadLine> Lines, long Shown) Build(ApprovalPayload payload, long budget)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var lines = new List<ApprovalPayloadLine>();
        long shown = 0;
        for (var index = 0; index < payload.Parts.Count; index++)
        {
            var part = payload.Parts[index];
            if (part.Edit is { } edit)
            {
                lines.Add(new ApprovalPayloadNote(EditNote(edit, index + 1, payload.Parts.Count)));
            }

            if (part.Text is not { } text)
            {
                continue;
            }

            if (text.Length == 0)
            {
                lines.Add(new ApprovalPayloadNote("The file is empty."));
                continue;
            }

            var position = 0;
            while (position < text.Length && shown < budget)
            {
                var take = (int)Math.Min(ChunkLength, budget - shown);
                var end = Math.Min(position + take, text.Length);
                if (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
                {
                    end--;
                }

                if (end == position)
                {
                    // The budget left is one code unit and the next code point needs two: stop here.
                    return (lines, shown);
                }

                lines.Add(new ApprovalPayloadChunk(ApprovalText.MakeVisiblePart(text, position, end)));
                shown += end - position;
                position = end;
            }

            if (position < text.Length)
            {
                return (lines, shown);
            }
        }

        return (lines, shown);
    }

    private static string EditNote(ApprovalFileEdit edit, int number, int count)
    {
        var which = string.Format(CultureInfo.CurrentCulture, "Edit {0} of {1}", number, count);
        return edit.Kind switch
        {
            ApprovalFileEditKind.Creation => which + ", creation. Content to be written:",
            ApprovalFileEditKind.Deletion => which + ", deletion. Nothing is written: the file is deleted.",
            ApprovalFileEditKind.Move => which + ", move. Content to be written at the destination:",
            _ => which + ", change. Content to be written:",
        };
    }
}

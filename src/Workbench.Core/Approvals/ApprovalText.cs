using System.Text;

namespace Workbench.Core.Approvals;

/// <summary>
/// Makes untrusted approval text safe to show without changing what it says (WB-037, SEC-10).
/// The literal text stays in <see cref="ApprovalRequest"/>; this is only the display form.
/// </summary>
public static class ApprovalText
{
    /// <summary>
    /// Returns the text with every control, line-break, bidirectional and invisible formatting
    /// character shown as a visible <c>\n</c>, <c>\t</c>, <c>\r</c> or <c>\u{XXXX}</c> escape. A
    /// backslash is shown as it is. Every other character, including spaces, is unchanged, so the
    /// display has the same length and order as the command plus the escapes.
    /// </summary>
    public static string MakeVisible(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder? builder = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var replacement = Replacement(c);
            if (replacement is null)
            {
                builder?.Append(c);
                continue;
            }

            builder ??= new StringBuilder(text.Length + 8).Append(text, 0, i);
            builder.Append(replacement);
        }

        return builder?.ToString() ?? text;
    }

    private static string? Replacement(char c) => c switch
    {
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        _ when char.IsControl(c) || IsInvisibleFormat(c) => $"\\u{{{(int)c:X4}}}",
        _ => null,
    };

    private static bool IsInvisibleFormat(char c) =>
        c is '\u00AD' or '\u061C' or '\u180E'
        || (c >= '\u200B' && c <= '\u200F')
        || (c >= '\u2028' && c <= '\u202E')
        || (c >= '\u2060' && c <= '\u2064')
        || (c >= '\u2066' && c <= '\u206F')
        || c == '\uFEFF';
}

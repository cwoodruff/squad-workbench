using System.Text;

namespace Workbench.Core.Approvals;

/// <summary>
/// Makes untrusted approval text safe to show without changing what it says (WB-037, SEC-10).
/// The literal text stays in <see cref="ApprovalRequest"/>; this is only the display form.
/// </summary>
public static class ApprovalText
{
    /// <summary>
    /// The words put before a member name the model supplied (ADR-0004 <c>MemberAttribution</c>:
    /// which dispatch an event belongs to is reliable, its name is not). The approval card and the
    /// transcript use the same words, so a name never reads as a verified roster name (SEC-10, #196).
    /// </summary>
    public const string ReportedNameLabel = "Reported by the agent, not verified: ";

    /// <summary>
    /// A member name the model supplied, as it is shown: <see cref="ReportedNameLabel"/> and then the
    /// name through <see cref="MakeVisible"/>, so the name cannot add a line or hide a character.
    /// </summary>
    public static string ReportedName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return ReportedNameLabel + MakeVisible(name);
    }

    /// <summary>
    /// Returns the text with every control, line-break, bidirectional, invisible and space-like
    /// character shown as a visible <c>\n</c>, <c>\t</c>, <c>\r</c> or <c>\u{XXXX}</c> escape (four to
    /// six hex digits; characters outside the Basic Multilingual Plane are escaped as one code point).
    /// Every other character, including the ordinary space U+0020, is unchanged, so the display has
    /// the same order as the command.
    /// </summary>
    /// <remarks>
    /// The mapping is reversible, so an escape can never be confused with text: a backslash is
    /// shown as <c>\\</c> when it is followed by <c>n</c>, <c>t</c>, <c>r</c>, <c>u</c> or another
    /// backslash (the characters that would make it look like an escape), and as itself otherwise,
    /// so a Windows path such as <c>C:\Temp</c> reads as it is. A lone <c>\</c> followed by anything
    /// else is a literal backslash; <c>\n</c> is a line feed and <c>\\n</c> is a backslash and an
    /// <c>n</c>. Invisible characters hidden here: controls, format characters (which include the
    /// Unicode Tag block U+E0000-E007F), variation selectors, the combining grapheme joiner U+034F,
    /// the Hangul fillers U+115F, U+1160, U+3164 and U+FFA0, the braille blank U+2800, any unpaired
    /// surrogate, and every space separator (Unicode category Zs) other than U+0020: U+00A0, U+1680,
    /// U+2000-200A, U+202F, U+205F and U+3000, which would otherwise read as ordinary spaces (#195).
    /// </remarks>
    public static string MakeVisible(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder? builder = null;
        var i = 0;
        while (i < text.Length)
        {
            var (value, length) = CodePointAt(text, i);
            string? replacement;
            if (value == '\\')
            {
                // Doubled when what follows is, or would be shown as, something an escape starts with.
                var follows = i + 1 < text.Length ? CodePointAt(text, i + 1) : (Value: -1, Length: 0);
                replacement = follows.Value is 'n' or 't' or 'r' or 'u' or '\\' || Escape(follows.Value) is not null
                    ? "\\\\"
                    : null;
            }
            else
            {
                replacement = Escape(value);
            }

            if (replacement is null)
            {
                builder?.Append(text, i, length);
            }
            else
            {
                builder ??= new StringBuilder(text.Length + 8).Append(text, 0, i);
                builder.Append(replacement);
            }

            i += length;
        }

        return builder?.ToString() ?? text;
    }

    /// <summary>The code point at <paramref name="index"/> and its length in chars; an unpaired surrogate is its own code point.</summary>
    private static (int Value, int Length) CodePointAt(string text, int index) =>
        char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
            ? (char.ConvertToUtf32(text[index], text[index + 1]), 2)
            : (text[index], 1);

    /// <summary>The escape for a code point that is not shown as itself, or null. Never for a backslash.</summary>
    private static string? Escape(int value) => value switch
    {
        -1 or '\\' => null,
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        _ when value is >= 0xD800 and <= 0xDFFF || IsHidden(value) => $"\\u{{{value:X4}}}",
        _ => null,
    };

    private static bool IsHidden(int value)
    {
        if (value == ' ')
        {
            return false;
        }

        if (value is 0x034F or 0x115F or 0x1160 or 0x3164 or 0xFFA0 or 0x2800 or 0x180E
            or (>= 0xFE00 and <= 0xFE0F) or (>= 0x180B and <= 0x180D) or (>= 0xE0100 and <= 0xE01EF)
            or (>= 0xE0000 and <= 0xE007F))
        {
            return true;
        }

        var category = value <= 0xFFFF
            ? char.GetUnicodeCategory((char)value)
            : System.Globalization.CharUnicodeInfo.GetUnicodeCategory(value);
        return category is System.Globalization.UnicodeCategory.Control
            or System.Globalization.UnicodeCategory.Format
            or System.Globalization.UnicodeCategory.SpaceSeparator
            or System.Globalization.UnicodeCategory.LineSeparator
            or System.Globalization.UnicodeCategory.ParagraphSeparator;
    }
}

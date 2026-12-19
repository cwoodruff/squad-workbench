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
    /// The app's warning for a <c>write</c> request that asks to bypass the sandbox (spec 2.11). App
    /// text: the card shows it above the payload and the transcript records it.
    /// </summary>
    public const string SandboxBypassWarning = "Asks to write outside the sandbox";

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
        return MakeVisiblePart(text, 0, text.Length);
    }

    /// <summary>
    /// <see cref="MakeVisible"/> for the part of <paramref name="text"/> from
    /// <paramref name="start"/> to <paramref name="end"/>, with what follows the part as context: a
    /// backslash at the end of the part is shown as it would be in the whole text. So the parts of a
    /// text cut at code-point boundaries (<see cref="CutIndex"/>) put back together are exactly
    /// <see cref="MakeVisible"/> of the whole, and an escape is never split (spec 2.11:
    /// untrusted text is cut before it is escaped, never after).
    /// </summary>
    public static string MakeVisiblePart(string text, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(start);
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(end, text.Length);

        StringBuilder? builder = null;
        var i = start;
        while (i < end)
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
                builder ??= new StringBuilder(end - start + 8).Append(text, start, i - start);
                builder.Append(replacement);
            }

            i += length;
        }

        return builder?.ToString() ?? (start == 0 && end == text.Length ? text : text[start..end]);
    }

    /// <summary>
    /// The index at which to cut <paramref name="text"/> to keep at most <paramref name="max"/> UTF-16
    /// code units: <paramref name="max"/> itself, or one less when that would split a surrogate pair,
    /// so the cut is on a code-point boundary. The text's length when it is not longer than
    /// <paramref name="max"/>.
    /// </summary>
    public static int CutIndex(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfNegative(max);
        if (text.Length <= max)
        {
            return text.Length;
        }

        return max > 0 && char.IsHighSurrogate(text[max - 1]) && char.IsLowSurrogate(text[max]) ? max - 1 : max;
    }

    /// <summary>
    /// Untrusted text shortened for display (spec 2.11): the raw text is cut on a code-point boundary
    /// at most <paramref name="max"/> code units long, then escaped by <see cref="MakeVisible"/>.
    /// Returns the escaped part and how many raw code units were cut. The caller shows the count as app
    /// text outside the escaped part (<see cref="CutMarker"/>).
    /// </summary>
    public static (string Shown, int Hidden) Shorten(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cut = CutIndex(text, max);
        return (MakeVisiblePart(text, 0, cut), text.Length - cut);
    }

    /// <summary>
    /// The app's words for a cut (spec 2.11): how many characters are not shown. App text, never part of
    /// the escaped text, and styled differently from it.
    /// </summary>
    public static string CutMarker(long hidden) =>
        hidden == 1
            ? "[1 more character not shown]"
            : "[" + hidden.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " more characters not shown]";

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

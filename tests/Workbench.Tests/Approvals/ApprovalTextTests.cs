using Workbench.Core.Approvals;

namespace Workbench.Tests.Approvals;

public sealed class ApprovalTextTests
{
    [Fact]
    public void PlainTextIsReturnedUnchanged()
    {
        const string Text = "git commit -m \"héllo wörld 日本\" && echo 'a b'";
        Assert.Same(Text, ApprovalText.MakeVisible(Text));
    }

    [Theory]
    [InlineData("a\nb", "a\\nb")]
    [InlineData("a\r\nb", "a\\r\\nb")]
    [InlineData("a\tb", "a\\tb")]
    [InlineData("a\0b", "a\\u{0000}b")]
    [InlineData("a\u007Fb", "a\\u{007F}b")]
    [InlineData("a\u200Bb", "a\\u{200B}b")]
    [InlineData("a\u202Eb", "a\\u{202E}b")]
    [InlineData("a\uFEFFb", "a\\u{FEFF}b")]
    [InlineData("a\u2028b", "a\\u{2028}b")]
    [InlineData("  lead and trail  ", "  lead and trail  ")]
    public void ControlAndInvisibleCharactersBecomeVisibleEscapes(string input, string expected) =>
        Assert.Equal(expected, ApprovalText.MakeVisible(input));

    // The invisible classes that survive a UTF-16 char-by-char scan (Bishop's #174 review): each is shown as one code point.
    [Theory]
    [Trait("Security", "SEC-10")]
    [InlineData("ls\U000E0001", "ls\\u{E0001}")] // language tag
    [InlineData("ls\U000E0041\U000E0042", "ls\\u{E0041}\\u{E0042}")] // tag letters: hidden ASCII
    [InlineData("ls\U000E007F", "ls\\u{E007F}")] // cancel tag
    [InlineData("a\uFE0Fb", "a\\u{FE0F}b")] // variation selector
    [InlineData("a\uFE00b", "a\\u{FE00}b")]
    [InlineData("a\U000E0100b", "a\\u{E0100}b")] // variation selector supplement
    [InlineData("a\U000E01EFb", "a\\u{E01EF}b")]
    [InlineData("a\u034Fb", "a\\u{034F}b")] // combining grapheme joiner
    [InlineData("a\u3164b", "a\\u{3164}b")] // Hangul fillers
    [InlineData("a\u115Fb", "a\\u{115F}b")]
    [InlineData("a\u1160b", "a\\u{1160}b")]
    [InlineData("a\uFFA0b", "a\\u{FFA0}b")]
    [InlineData("a\u2800b", "a\\u{2800}b")] // braille blank
    [InlineData("a\u180Bb", "a\\u{180B}b")] // Mongolian free variation selector
    public void InvisibleCharactersOutsideTheBasicSetAreShownAsOneCodePoint(string input, string expected) =>
        Assert.Equal(expected, ApprovalText.MakeVisible(input));

    // #195: every space separator (Unicode Zs) except U+0020 would read as an ordinary space, so each is shown as one code point.
    [Theory]
    [Trait("Security", "SEC-10")]
    [InlineData("a\u00A0b", "a\\u{00A0}b")]
    [InlineData("a\u1680b", "a\\u{1680}b")]
    [InlineData("a\u2000b", "a\\u{2000}b")]
    [InlineData("a\u2001b", "a\\u{2001}b")]
    [InlineData("a\u2002b", "a\\u{2002}b")]
    [InlineData("a\u2003b", "a\\u{2003}b")]
    [InlineData("a\u2004b", "a\\u{2004}b")]
    [InlineData("a\u2005b", "a\\u{2005}b")]
    [InlineData("a\u2006b", "a\\u{2006}b")]
    [InlineData("a\u2007b", "a\\u{2007}b")]
    [InlineData("a\u2008b", "a\\u{2008}b")]
    [InlineData("a\u2009b", "a\\u{2009}b")]
    [InlineData("a\u200Ab", "a\\u{200A}b")]
    [InlineData("a\u202Fb", "a\\u{202F}b")]
    [InlineData("a\u205Fb", "a\\u{205F}b")]
    [InlineData("a\u3000b", "a\\u{3000}b")]
    public void SpaceLikeCharactersAreShownAsOneCodePoint(string input, string expected) =>
        Assert.Equal(expected, ApprovalText.MakeVisible(input));

    [Fact]
    [Trait("Security", "SEC-10")]
    public void EverySpaceSeparatorButTheOrdinarySpaceIsEscaped()
    {
        // The whole Zs category as the runtime's Unicode data defines it, so a space added there is escaped too.
        for (var value = 0; value <= 0xFFFF; value++)
        {
            if (value is >= 0xD800 and <= 0xDFFF || char.GetUnicodeCategory((char)value) != System.Globalization.UnicodeCategory.SpaceSeparator)
            {
                continue;
            }

            var text = "a" + (char)value + "b";
            Assert.Equal(value == ' ' ? text : $"a\\u{{{value:X4}}}b", ApprovalText.MakeVisible(text));
        }
    }

    [Fact]
    public void UnpairedSurrogatesAreShownAsEscapesAndAPairIsOneCodePoint()
    {
        // Built at run time: a lone surrogate does not survive test-case serialization.
        Assert.Equal("a\\u{D800}b\\u{DC00}c", ApprovalText.MakeVisible("a" + '\uD800' + "b" + '\uDC00' + "c"));
        Assert.Equal("\\u{DC00}\\u{D800}", ApprovalText.MakeVisible("\uDC00\uD800"));
        Assert.Equal("x\\u{E0041}", ApprovalText.MakeVisible("x\uDB40\uDC41"));
    }

    [Fact]
    public void VisibleCharactersOutsideTheBasicMultilingualPlaneAreNotChanged()
    {
        const string Text = "echo \U0001F600 \U00020BB7 e\u0301";
        Assert.Same(Text, ApprovalText.MakeVisible(Text));
    }

    [Theory]
    [InlineData("C:\\Temp\\file.txt", "C:\\Temp\\file.txt")] // a path reads as it is
    [InlineData("grep a\\.b", "grep a\\.b")]
    [InlineData("a\\nb", "a\\\\nb")] // backslash, n: not a line feed
    [InlineData("a\nb", "a\\nb")] // a line feed
    [InlineData("a\\u{202E}b", "a\\\\u{202E}b")] // the text of an escape, not the character
    [InlineData("a\u202Eb", "a\\u{202E}b")]
    [InlineData("a\\\nb", "a\\\\\\nb")] // backslash then a line feed
    [InlineData("a\\\\b", "a\\\\\\b")] // two backslashes: the first is doubled
    [InlineData("a\\", "a\\")] // trailing backslash
    [InlineData("a\\\u200B", "a\\\\\\u{200B}")] // backslash then a hidden character
    public void ALiteralBackslashIsToldApartFromAnEscape(string input, string expected) =>
        Assert.Equal(expected, ApprovalText.MakeVisible(input));

    [Fact]
    [Trait("Security", "SEC-10")]
    public void TheDisplayFormCanAlwaysBeReadBackToTheExactText()
    {
        var random = new Random(44);
        const string Alphabet = "ab\\nrtu{}0 \n\r\t\u202E\u200B\u034F\u3164\uFE0F\uD800\u00E9\u00A0\u2007\u3000";
        for (var round = 0; round < 5_000; round++)
        {
            var chars = Enumerable.Range(0, random.Next(0, 12)).Select(_ => Alphabet[random.Next(Alphabet.Length)]).ToArray();
            var text = new string(chars);
            if (random.Next(4) == 0)
            {
                text += "\U000E0041x";
            }

            Assert.Equal(text, Decode(ApprovalText.MakeVisible(text)));
        }
    }

    /// <summary>Reads a display form back: <c>\\</c> a backslash, <c>\n \r \t</c> controls, <c>\u{X}</c> a code point, a lone backslash itself.</summary>
    internal static string Decode(string display)
    {
        var text = new System.Text.StringBuilder();
        for (var i = 0; i < display.Length; i++)
        {
            if (display[i] != '\\' || i + 1 >= display.Length)
            {
                text.Append(display[i]);
                continue;
            }

            switch (display[i + 1])
            {
                case '\\': text.Append('\\'); i++; break;
                case 'n': text.Append('\n'); i++; break;
                case 'r': text.Append('\r'); i++; break;
                case 't': text.Append('\t'); i++; break;
                case 'u' when i + 2 < display.Length && display[i + 2] == '{':
                    var end = display.IndexOf('}', i);
                    var value = Convert.ToInt32(display[(i + 3)..end], 16);
                    text.Append(value is >= 0xD800 and <= 0xDFFF ? ((char)value).ToString() : char.ConvertFromUtf32(value));
                    i = end;
                    break;
                default: text.Append('\\'); break;
            }
        }

        return text.ToString();
    }

    [Fact]
    public void DisplayIsNullWhenTheRuntimeSentNoCommand()
    {
        var request = new ApprovalRequest
        {
            Id = ApprovalId.New(),
            SessionId = "s",
            Kind = PermissionKind.Shell,
            RuntimeKind = "shell",
            Title = "t",
            RequestedAt = DateTimeOffset.UnixEpoch,
        };

        Assert.Null(request.CommandDisplay);
    }

    // #181, spec 2.11: untrusted text is cut on a code-point boundary before it is escaped, never after.
    // Cut anywhere, the escaped parts put back together are the escaped whole: no escape is split, and a
    // backslash before the cut reads as it does in the whole text.
    [Fact]
    [Trait("Security", "SEC-10")]
    [Trait("Category", "181")]
    public void ATextCutAtAnyCodePointBoundaryEscapesToPartsThatMakeTheEscapedWhole()
    {
        const string Text = "a\\nb\\\\u\U0001F600\u202E\\\U000E0041\t\\x\u0007\\";
        var whole = ApprovalText.MakeVisible(Text);
        for (var max = 0; max <= Text.Length; max++)
        {
            var cut = ApprovalText.CutIndex(Text, max);
            Assert.True(cut <= max);
            Assert.False(cut > 0 && cut < Text.Length && char.IsHighSurrogate(Text[cut - 1]) && char.IsLowSurrogate(Text[cut]), $"Cut {cut} splits a surrogate pair.");
            Assert.Equal(whole, ApprovalText.MakeVisiblePart(Text, 0, cut) + ApprovalText.MakeVisiblePart(Text, cut, Text.Length));
        }
    }

    [Fact]
    [Trait("Security", "SEC-10")]
    [Trait("Category", "181")]
    public void ShortenedTextIsEscapedAfterTheCutAndCountsWhatWasCut()
    {
        var (shown, hidden) = ApprovalText.Shorten("ab\U0001F600cd", 3);
        Assert.Equal("ab", shown);
        Assert.Equal(4, hidden);

        (shown, hidden) = ApprovalText.Shorten("\u0007\u0007xyz", 2);
        Assert.Equal("\\u{0007}\\u{0007}", shown);
        Assert.Equal(3, hidden);

        Assert.Equal("[1 more character not shown]", ApprovalText.CutMarker(1));
        Assert.Equal(("whole", 0), ApprovalText.Shorten("whole", 10));
    }
}

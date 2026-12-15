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
}

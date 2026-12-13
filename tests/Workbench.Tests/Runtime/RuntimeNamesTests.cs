using Workbench.Core.Runtime;
using Workbench.Tests.SquadContext;

namespace Workbench.Tests.Runtime;

/// <summary>
/// The SEC-11 pattern <c>^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$</c>, applied exactly. The checklist's
/// proposed <c>Sec11_ValidNames_Accepted</c>.
/// </summary>
public sealed class RuntimeNamesTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("Z")]
    [InlineData("0")]
    [InlineData("squad")]
    [InlineData("claude-sonnet-5.5")]
    [InlineData("a.b_c-d")]
    [InlineData("9-")]
    [InlineData("x.")]
    [Trait("Security", "SEC-11")]
    public void ValidNamesAreAccepted(string name) => Assert.True(RuntimeNames.IsValid(name));

    [Fact]
    [Trait("Security", "SEC-11")]
    public void SixtyFourCharactersIsTheLimit()
    {
        Assert.True(RuntimeNames.IsValid("a" + new string('-', 63)));
        Assert.True(RuntimeNames.IsValid(new string('7', RuntimeNames.MaxLength)));
        Assert.False(RuntimeNames.IsValid(new string('7', RuntimeNames.MaxLength + 1)));
    }

    [Theory]
    [MemberData(nameof(InvalidNames.Clr), MemberType = typeof(InvalidNames))]
    [Trait("Security", "SEC-11")]
    public void InvalidNamesAreRejected(string name) => Assert.False(RuntimeNames.IsValid(name));

    [Fact]
    [Trait("Security", "SEC-11")]
    public void NullIsNotAName() => Assert.False(RuntimeNames.IsValid(null));

    /// <summary>Every ASCII character outside the pattern's classes is rejected in every position.</summary>
    [Fact]
    [Trait("Security", "SEC-11")]
    public void EveryOtherAsciiCharacterIsRejected()
    {
        for (var c = '\0'; c < 128; c++)
        {
            var allowedInside = char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-';

            Assert.Equal(char.IsAsciiLetterOrDigit(c), RuntimeNames.IsValid(c.ToString()));
            Assert.Equal(allowedInside, RuntimeNames.IsValid("a" + c));
            Assert.Equal(allowedInside, RuntimeNames.IsValid("a" + c + "b"));
        }
    }

    [Fact]
    [Trait("Security", "SEC-11")]
    public void EnsureValidOrNullPassesNullAndValidNames()
    {
        Assert.Null(RuntimeNames.EnsureValidOrNull(null, "name"));
        Assert.Equal("squad", RuntimeNames.EnsureValidOrNull("squad", "name"));
        Assert.Equal("name", Assert.Throws<ArgumentException>(() => RuntimeNames.EnsureValidOrNull("--yolo", "name")).ParamName);
    }
}

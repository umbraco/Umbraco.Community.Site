using UmbracoCommunity.Web.Features.Profiles;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileTextTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  \t\n ", null)]
    [InlineData("  hello  ", "hello")]
    public void Normalize_trims_and_turns_blank_text_into_null(string? input, string? expected)
    {
        Assert.Equal(expected, ProfileText.Normalize(input));
    }

    [Fact]
    public void NormalizeAndTruncate_leaves_short_text_alone()
    {
        Assert.Equal("short", ProfileText.NormalizeAndTruncate(" short ", 10));
    }

    [Fact]
    public void NormalizeAndTruncate_cuts_long_text_to_the_limit()
    {
        Assert.Equal("abcd", ProfileText.NormalizeAndTruncate("abcdefghij", 4));
    }

    [Fact]
    public void NormalizeAndTruncate_does_not_split_a_surrogate_pair()
    {
        // "ab" followed by an emoji made of two UTF-16 code units.
        var text = "ab\U0001F600cd";

        Assert.Equal("ab", ProfileText.NormalizeAndTruncate(text, 3));
    }
}

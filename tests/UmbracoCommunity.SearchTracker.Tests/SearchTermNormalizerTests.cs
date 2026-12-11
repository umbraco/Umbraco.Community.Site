using UmbracoCommunity.SearchTracker.Recording;

namespace UmbracoCommunity.SearchTracker.Tests;

public class SearchTermNormalizerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t ")]
    public void Returns_null_for_empty_input(string? raw)
        => Assert.Null(SearchTermNormalizer.Normalize(raw, 100));

    [Fact]
    public void Lower_cases_and_collapses_whitespace()
        => Assert.Equal("block grid editor", SearchTermNormalizer.Normalize("  Block   GRID\tEditor ", 100));

    [Fact]
    public void Masks_email_addresses()
        => Assert.Equal("contact [email] please", SearchTermNormalizer.Normalize("contact Jane.Doe@example.com please", 100));

    [Theory]
    [InlineData("call +45 12 34 56 78", "call [number]")]
    [InlineData("call 12 34 56 78", "call [number]")]
    [InlineData("call (+45) 1234 5678", "call [number]")]
    [InlineData("order 12345678", "order [number]")]
    public void Masks_long_numbers(string raw, string expected)
        => Assert.Equal(expected, SearchTermNormalizer.Normalize(raw, 100));

    [Theory]
    [InlineData("umbraco 13.2.1", "umbraco 13.2.1")]
    [InlineData("codegarden 2026", "codegarden 2026")]
    [InlineData("codegarden 2026 2027", "codegarden 2026 2027")]
    [InlineData("upgrade 14.0.1 to 16.2.0", "upgrade 14.0.1 to 16.2.0")]
    [InlineData("v13 v14 v15", "v13 v14 v15")]
    public void Keeps_short_numbers_and_versions(string raw, string expected)
        => Assert.Equal(expected, SearchTermNormalizer.Normalize(raw, 100));

    [Fact]
    public void Truncates_to_max_length()
        => Assert.Equal("abcdefghij", SearchTermNormalizer.Normalize("abcdefghij klm", 11));

    [Fact]
    public void Replaces_control_characters()
        => Assert.Equal("a b", SearchTermNormalizer.Normalize("a\u0000b", 100));
}

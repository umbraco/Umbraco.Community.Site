using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Feeds.CommunityBlogs;

public class CommunityBlogAuthorTests
{
    private static CommunityBlogAuthor[] Authors(params string[] names)
        => names.Select(n => new CommunityBlogAuthor(n, null, null)).ToArray();

    [Theory]
    [InlineData(new string[0], null)]
    [InlineData(new[] { "A" }, "A")]
    [InlineData(new[] { "A", "B" }, "A & B")]
    [InlineData(new[] { "A", "B", "C" }, "A, B & C")]
    [InlineData(new[] { "A", "B", "C", "D" }, "A, B, C & D")]
    public void JoinNames_lists_names_with_commas_and_a_final_ampersand(string[] names, string? expected)
    {
        Assert.Equal(expected, CommunityBlogAuthor.JoinNames(Authors(names)));
    }

    [Fact]
    public void Separator_matches_JoinNames()
    {
        var authors = Authors("A", "B", "C");

        Assert.Equal(CommunityBlogAuthor.JoinNames(authors),
            string.Concat(authors.Select((a, i) => CommunityBlogAuthor.Separator(i, authors.Length) + a.Name)));
    }

    [Fact]
    public void Distinct_drops_nameless_authors_and_repeats_but_keeps_namesakes_with_other_profiles()
    {
        var result = CommunityBlogAuthor.Distinct(
        [
            new CommunityBlogAuthor("Jane", "https://a.example/a.png", "https://jane.example"),
            null,
            new CommunityBlogAuthor(" ", null, null),
            new CommunityBlogAuthor("JANE", null, "https://jane.example"),
            new CommunityBlogAuthor("Jane", null, "https://other-jane.example"),
        ]);

        Assert.Equal(
            new[]
            {
                new CommunityBlogAuthor("Jane", "https://a.example/a.png", "https://jane.example"),
                new CommunityBlogAuthor("Jane", null, "https://other-jane.example"),
            },
            result);
    }

    [Theory]
    [InlineData("Bernadet Goey", "BG")]
    [InlineData("Dutch Umbraco Alliance", "DA")]
    [InlineData("kim", "K")]
    [InlineData("  Jane   (JD) Doe ", "JD")]
    [InlineData("(x)", "(")]
    public void Initials_are_the_first_letters_of_the_first_and_last_words(string name, string expected)
    {
        Assert.Equal(expected, new CommunityBlogAuthor(name, null, null).Initials);
    }
}

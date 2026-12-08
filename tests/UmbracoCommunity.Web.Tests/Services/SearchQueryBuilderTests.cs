using UmbracoCommunity.Web.Services;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Services;

public class SearchQueryBuilderTests
{
    private static readonly string[] Fields = ["nodeName", "bodyText"];
    private static readonly string[] FuzzyFields = ["nodeName"];

    [Fact]
    public void Terms_DropsFillerWordsAndPunctuation()
    {
        Assert.Equal(new[] { "speaking", "codegarden" }, SearchQueryBuilder.Terms("Who is SPEAKING at Codegarden?!"));
    }

    [Fact]
    public void Terms_FoldsAccents()
    {
        Assert.Equal(new[] { "cafe", "angstrom", "kobenhavn", "strasse", "aero" }, SearchQueryBuilder.Terms("Café Ångström København Straße Ærø"));
    }

    [Theory]
    [InlineData("speaking", "speak")]
    [InlineData("speakers", "speak")]
    [InlineData("speaker", "speak")]
    [InlineData("tickets", "ticket")]
    [InlineData("garder", "gard")]
    [InlineData("forms", "form")]
    [InlineData("news", "news")]
    [InlineData("umbraco", "umbraco")]
    public void Root_StripsCommonEndings(string term, string expected)
    {
        Assert.Equal(expected, SearchQueryBuilder.Root(term));
    }

    [Fact]
    public void Build_MatchesExactRootAndTyposWithTitleWeighting_TyposOnlyOnFuzzyFields()
    {
        var query = SearchQueryBuilder.Build("who is speaking", Fields, "nodeName", FuzzyFields);

        Assert.Equal(
            "nodeName:speaking^9 nodeName:speak*^4.5 nodeName:speaking~2^1.5 " +
            "bodyText:speaking^3 bodyText:speak*^1.5",
            query);
    }

    [Fact]
    public void Build_SkipsFuzzyForShortWords()
    {
        Assert.DoesNotContain("~", SearchQueryBuilder.Build("mvp", Fields, "nodeName", FuzzyFields));
    }

    [Theory]
    [InlineData("")]
    [InlineData("who is the")]
    [InlineData("?!")]
    public void Build_ReturnsNullWithoutSearchableWords(string query)
    {
        Assert.Null(SearchQueryBuilder.Build(query, Fields, "nodeName", FuzzyFields));
    }
}

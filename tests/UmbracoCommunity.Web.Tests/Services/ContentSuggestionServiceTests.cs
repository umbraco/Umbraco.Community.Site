using UmbracoCommunity.Web.Services;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Services;

public class ContentSuggestionServiceTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t ")]
    public void NormaliseQuery_Empty_ReturnsNull(string? query)
    {
        Assert.Null(ContentSuggestionService.NormaliseQuery(query));
    }

    [Fact]
    public void NormaliseQuery_CollapsesWhitespaceAndLowerCases()
    {
        Assert.Equal("how much is a ticket", ContentSuggestionService.NormaliseQuery("  How much   is a\tTICKET "));
    }

    [Fact]
    public void NormaliseQuery_CapsLength()
    {
        var query = new string('a', ContentSuggestionService.MaxQueryLength + 50);

        var normalised = ContentSuggestionService.NormaliseQuery(query);
        Assert.NotNull(normalised);
        Assert.Equal(ContentSuggestionService.MaxQueryLength, normalised.Length);
    }

    [Fact]
    public void SelectSuggestionIds_KeepsSearchablePagesOnThisSiteInOrder()
    {
        var candidates = new[]
        {
            new ContentSuggestionService.SuggestionCandidate(10, 1, true),
            new ContentSuggestionService.SuggestionCandidate(20, 2, true),
            new ContentSuggestionService.SuggestionCandidate(30, 1, false),
            new ContentSuggestionService.SuggestionCandidate(40, 1, true),
            new ContentSuggestionService.SuggestionCandidate(10, 1, true),
            new ContentSuggestionService.SuggestionCandidate(50, 1, true),
        };

        Assert.Equal(new[] { 10, 40 }, ContentSuggestionService.SelectSuggestionIds(candidates, tenantRootId: 1, count: 2));
    }
}

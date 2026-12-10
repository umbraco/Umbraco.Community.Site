using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

public class SeasonCardContentFinderTests
{
    private const string ShareId = "AbCdEfGhIjKlMnOpQrSt-_";

    [Theory]
    [InlineData("/wrapped/" + ShareId, "/")]
    [InlineData("/wrapped/" + ShareId + "/", "/")]
    [InlineData("/WRAPPED/" + ShareId, "/")]
    [InlineData("/codegarden/wrapped/" + ShareId, "/codegarden/")]
    public void The_share_id_is_read_from_a_card_path_under_the_tenant_root(string path, string rootUrl)
    {
        Assert.Equal(ShareId, SeasonCardContentFinder.ShareIdFor(path, rootUrl));
    }

    [Theory]
    [InlineData("/wrapped/", "/")]
    [InlineData("/wrapped/short", "/")]
    [InlineData("/wrapped/" + ShareId + ".png", "/")]
    [InlineData("/wrapped/" + ShareId + "/more", "/")]
    [InlineData("/other/wrapped/" + ShareId, "/")]
    [InlineData("/cards/" + ShareId, "/")]
    [InlineData("/wrapped/" + ShareId, "/codegarden/")]
    [InlineData("/wrapped/" + ShareId, "#")]
    [InlineData("/wrapped/" + ShareId, null)]
    public void Anything_else_is_not_a_card(string path, string? rootUrl)
    {
        Assert.Null(SeasonCardContentFinder.ShareIdFor(path, rootUrl));
    }
}

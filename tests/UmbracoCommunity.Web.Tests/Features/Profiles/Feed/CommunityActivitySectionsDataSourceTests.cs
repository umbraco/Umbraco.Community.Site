using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

public sealed class CommunityActivitySectionsDataSourceTests
{
    [Fact]
    public void Offers_each_section_once_in_the_profile_pages_order_with_its_label()
    {
        var items = CommunityActivitySectionsDataSource.Items(
            [PlatformActivityGroups.PullRequests, "something-new", PlatformActivityGroups.Blog, PlatformActivityGroups.Blog]).ToList();

        Assert.Equal(new[] { PlatformActivityGroups.Blog, PlatformActivityGroups.PullRequests, "something-new" }, items.Select(i => i.Value));
        Assert.Equal(new[] { "Blog posts", "Pull requests", "something-new" }, items.Select(i => i.Name));
    }
}

using FluentAssertions;
using Microsoft.AspNetCore.Http;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

/// <summary>The Community activity block's links and page size.</summary>
public class CommunityActivityLinksTests
{
    private static readonly Guid PageKey = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateOnly Day = new(2026, 12, 7);

    [Fact]
    public void Load_more_link_keeps_other_blocks_query_and_replaces_its_own()
    {
        var url = CommunityActivityLinks.PageUrl(
            "/hub/", new QueryString("?page=2&activity-before=2026-01-01"), Day, "activity");

        url.Should().Be("/hub/?page=2&activity-before=2026-12-07#activity");
    }

    [Fact]
    public void Api_link_names_the_page_and_the_next_day()
    {
        CommunityActivityLinks.ApiUrl(PageKey, Day, 10, "activity", 3)
            .Should().Be("/api/community-activity/11111111-1111-1111-1111-111111111111?before=2026-12-07&take=10&anchor=activity&level=3");
    }

    [Theory]
    [InlineData("activity", "activity")]
    [InlineData("my-feed_2", "my-feed_2")]
    [InlineData("2fast", "fallback")] // ids start with a letter
    [InlineData("a\"><script>", "fallback")]
    [InlineData("", "fallback")]
    [InlineData(null, "fallback")]
    public void Only_uses_safe_anchors(string? anchor, string expected) =>
        CommunityActivityLinks.SafeAnchor(anchor, "fallback").Should().Be(expected);

    [Theory]
    [InlineData(null, ProfileFeed.DefaultPageSize)]
    [InlineData(0, ProfileFeed.DefaultPageSize)]
    [InlineData(-5, ProfileFeed.DefaultPageSize)]
    [InlineData(5, 5)]
    [InlineData(500, ProfileFeed.MaxPageSize)]
    public void Caps_the_page_size(int? requested, int expected) =>
        ProfileFeed.PageSizeFor(requested).Should().Be(expected);

    [Fact]
    public void Leaves_out_load_more_when_the_block_hides_it_or_on_the_last_page()
    {
        var feed = new ProfileFeedPage([], Day);

        Create(feed, showLoadMore: false).NextPageUrl.Should().BeNull();
        Create(ProfileFeedPage.Empty, showLoadMore: true).NextPageUrl.Should().BeNull();

        var view = Create(feed, showLoadMore: true);
        view.NextPageUrl.Should().Be("/hub/?activity-before=2026-12-07#activity");
        view.NextApiUrl.Should().Contain("before=2026-12-07");
    }

    private static CommunityActivityFeedView Create(ProfileFeedPage feed, bool showLoadMore) =>
        CommunityActivityFeedView.Create(feed, true, null, Day, "activity", 3, showLoadMore, PageKey, "/hub/", QueryString.Empty, 10);
}

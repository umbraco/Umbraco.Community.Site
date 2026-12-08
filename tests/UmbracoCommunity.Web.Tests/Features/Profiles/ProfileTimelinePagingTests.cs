using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileTimelinePagingTests
{
    private static IReadOnlyList<ProfileTimelineEntry> Entries(int count, string group = PlatformActivityGroups.Blog) =>
        Enumerable.Range(0, count)
            .Select(i => new ProfileTimelineEntry(group, "id" + i, "Entry " + i, null, null, DateTimeOffset.UtcNow.AddDays(-i), null, null))
            .ToList();

    [Fact]
    public void Entries_are_cut_into_pages_in_order()
    {
        var entries = Entries(ProfileTimeline.PageSize * 2 + 5);

        var first = ProfileTimeline.Paginate(entries, null, true, null);
        var third = ProfileTimeline.Paginate(entries, null, true, "3");

        Assert.Equal(3, first.PageCount);
        Assert.Equal(entries.Count, first.Total);
        Assert.Equal(ProfileTimeline.PageSize, first.Entries.Count());
        Assert.Equal(entries[0], first.Entries.First());
        Assert.Equal(3, third.Page);
        Assert.Equal(entries.Skip(ProfileTimeline.PageSize * 2), third.Entries);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("abc", 1)]
    [InlineData("0", 1)]
    [InlineData("-4", 1)]
    [InlineData("99", 3)]
    public void A_missing_or_bad_page_gives_the_nearest_real_page(string? requested, int expected) =>
        Assert.Equal(expected, ProfileTimeline.Paginate(Entries(ProfileTimeline.PageSize * 2 + 1), null, true, requested).Page);

    [Fact]
    public void Paging_counts_only_the_entries_that_match_the_filter()
    {
        var entries = Entries(40).Concat(Entries(5, PlatformActivityGroups.Videos)).ToList();

        var videos = ProfileTimeline.Paginate(entries, PlatformActivityGroups.Videos, true, null);

        Assert.Equal(5, videos.Total);
        Assert.Equal(1, videos.PageCount);
        Assert.NotEmpty(videos.Entries);
        Assert.All(videos.Entries, e => Assert.True(e.Group == PlatformActivityGroups.Videos));
    }

    [Fact]
    public void An_empty_timeline_is_one_empty_page()
    {
        var page = ProfileTimeline.Paginate([], null, true, "2");

        Assert.Equal((1, 1, 0), (page.Page, page.PageCount, page.Total));
        Assert.Empty(page.Entries);
    }
}

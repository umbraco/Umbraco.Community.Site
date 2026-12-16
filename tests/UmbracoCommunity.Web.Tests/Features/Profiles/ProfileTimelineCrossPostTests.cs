using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>Which social posts could be the same post (time and platform only) and how confirmed pairs merge.</summary>
public class ProfileTimelineCrossPostTests
{
    private static ProfileTimelineEntry Post(string platform, string text, int day, string id) =>
        new(PlatformActivityGroups.Social, id, text, "https://" + platform + ".example/" + id, null, new DateTimeOffset(2026, 3, day, 9, 0, 0, TimeSpan.Zero), platform, null);

    private static HashSet<string> Confirmed(params (string A, string B)[] pairs) =>
        pairs.Select(p => ProfileTimeline.PairKey(p.A, p.B)).ToHashSet();

    [Fact]
    public void Without_a_model_answer_nothing_is_merged()
    {
        Assert.Equal(2, ProfileTimeline.MergeCrossPosts([Post("mastodon", "Same text", 20, "m"), Post("bluesky", "Same text", 20, "b")]).Count());
    }

    [Fact]
    public void A_confirmed_pair_becomes_one_entry_listing_both_platforms()
    {
        var merged = ProfileTimeline.MergeCrossPosts(
            [Post("mastodon", "one", 20, "m"), Post("bluesky", "two", 20, "b")], Confirmed(("b", "m")));

        Assert.Equal("bluesky, mastodon", Assert.Single(merged).Meta);
    }

    [Fact]
    public void The_newest_post_leads_the_merged_entry()
    {
        var merged = ProfileTimeline.MergeCrossPosts(
            [Post("mastodon", "one", 20, "m"), Post("bluesky", "two", 21, "b")], Confirmed(("b", "m")));

        Assert.Equal("b", Assert.Single(merged).ActivityId);
    }

    [Fact]
    public void A_LinkedIn_post_with_a_copy_elsewhere_links_to_that_copy_and_keeps_its_id()
    {
        var merged = Assert.Single(ProfileTimeline.MergeCrossPosts(
            [Post("mastodon", "one", 20, "m"), Post("linkedin", "two", 21, "l"), Post("bluesky", "three", 20, "b")],
            Confirmed(("l", "m"), ("l", "b"))));

        Assert.Equal("l", merged.ActivityId);
        Assert.Equal("https://mastodon.example/m", merged.Url);
        Assert.Equal("bluesky, linkedin, mastodon", merged.Meta);
    }

    [Fact]
    public void A_post_only_on_LinkedIn_keeps_its_LinkedIn_link()
    {
        var merged = ProfileTimeline.MergeCrossPosts(
            [Post("linkedin", "one", 21, "l1"), Post("linkedin", "two", 20, "l2")], Confirmed(("l1", "l2")));

        Assert.Equal("https://linkedin.example/l1", Assert.Single(merged).Url);
    }

    [Fact]
    public void A_copy_on_the_same_platform_is_merged_and_the_platform_listed_once()
    {
        var merged = ProfileTimeline.MergeCrossPosts(
            [Post("mastodon", "one", 20, "m1"), Post("bluesky", "two", 20, "b"), Post("mastodon", "three", 20, "m2")],
            Confirmed(("m1", "b"), ("m2", "m1")));

        Assert.Equal("bluesky, mastodon", Assert.Single(merged).Meta);
    }

    [Fact]
    public void Four_copies_join_one_entry_even_when_one_is_only_confirmed_against_a_middle_copy()
    {
        var posts = new[]
        {
            Post("bluesky", "a", 6, "b"),
            Post("mastodon", "b", 5, "m"),
            Post("linkedin", "c", 5, "l"),
            Post("twitter", "d", 4, "t"),
        };

        Assert.Equal("bluesky, linkedin, mastodon, twitter", Assert.Single(ProfileTimeline.MergeCrossPosts(posts, Confirmed(("b", "m"), ("m", "l"), ("l", "t")))).Meta);
    }

    [Fact]
    public void Only_posts_within_six_hours_of_each_other_are_candidates()
    {
        var pairs = ProfileTimeline.CandidatePairs([
            Post("mastodon", "one", 20, "m"),
            Post("bluesky", "two", 20, "b"),
            Post("bluesky", "three", 20, "b2"),
            Post("linkedin", "next day", 21, "l"),
        ]);

        Assert.Equal(Confirmed(("b", "m"), ("b2", "m"), ("b", "b2")).Order(), pairs.Select(p => ProfileTimeline.PairKey(p.A.ActivityId, p.B.ActivityId)).Order());
    }

    [Fact]
    public void Posts_without_an_id_or_text_are_not_candidates()
    {
        Assert.Empty(ProfileTimeline.CandidatePairs([Post("mastodon", "one", 20, ""), Post("bluesky", "  ", 20, "b")]));
    }
}

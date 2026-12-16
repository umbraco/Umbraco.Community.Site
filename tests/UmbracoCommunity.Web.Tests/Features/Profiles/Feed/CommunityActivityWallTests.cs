using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

public class CommunityActivityWallTests
{
    [Theory]
    [InlineData(null, CommunityActivityWall.MaxVisible)]
    [InlineData(0, CommunityActivityWall.MaxVisible)]
    [InlineData(-5, CommunityActivityWall.MaxVisible)]
    [InlineData(4, 4)]
    [InlineData(25, CommunityActivityWall.MaxVisible)]
    public void Number_of_entries_is_how_many_cards_are_on_screen(int? requested, int expected) =>
        Assert.Equal(expected, CommunityActivityWall.VisibleFor(requested));

    [Fact]
    public void Shows_only_as_many_cards_as_asked_and_keeps_the_rest_waiting()
    {
        var entries = Enumerable.Range(0, 20).Select(i => Entry($"title-{i}")).ToList();

        var (shown, waiting) = CommunityActivityWall.Split(entries, visible: 4);

        Assert.Equal(4, shown.Count);
        Assert.Equal(16, waiting.Count);
    }

    [Fact]
    public void Shows_the_newest_cards_and_keeps_the_rest_waiting()
    {
        var entries = Enumerable.Range(0, 14).Select(i => Entry($"title-{i}")).ToList();

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Equal(entries.Take(CommunityActivityWall.MaxVisible), shown);
        Assert.Equal(entries.Skip(CommunityActivityWall.MaxVisible), waiting);
    }

    [Fact]
    public void Shows_everything_when_there_are_few_cards()
    {
        var entries = new[] { Entry("a"), Entry("b") };

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Equal(entries, shown);
        Assert.Empty(waiting);
    }

    [Fact]
    public void Keeps_at_most_the_card_limit()
    {
        var entries = Enumerable.Range(0, CommunityActivityWall.MaxCards + 20).Select(i => Entry($"title-{i}")).ToList();

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Equal(CommunityActivityWall.MaxCards, shown.Count + waiting.Count);
    }

    [Fact]
    public void Shows_one_card_per_topic_first_and_keeps_repeats_waiting()
    {
        var entries = new List<ProfileFeedEntry> { Entry("Holiday Cheer"), Entry("Holiday Cheer"), Entry("Holiday Cheer") };
        entries.AddRange(Enumerable.Range(0, 12).Select(i => Entry($"title-{i}")));

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Equal(CommunityActivityWall.MaxVisible, shown.Count);
        Assert.Equal(shown.Count, shown.Select(CommunityActivityWall.TopicOf).Distinct().Count());
        Assert.Equal(2, waiting.Count(e => e.Items[0].Title == "Holiday Cheer"));
    }

    [Fact]
    public void Shows_one_card_per_person_first_when_there_are_enough_people()
    {
        var busy = Person("Busy");
        var entries = new List<ProfileFeedEntry> { Entry("a", busy), Entry("b", busy), Entry("c", busy) };
        entries.AddRange(Enumerable.Range(0, 12).Select(i => Entry($"title-{i}")));

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Single(shown, e => e.Person == busy);
        Assert.Equal(2, waiting.Count(e => e.Person == busy));
    }

    [Fact]
    public void Never_shows_two_cards_about_one_thing_even_with_slots_to_spare()
    {
        var entries = new[] { Entry("a"), Entry("a"), Entry("b"), Entry("a") };

        var (shown, waiting) = CommunityActivityWall.Split(entries);

        Assert.Equal(new[] { "a", "b" }, shown.Select(e => e.Items[0].Title));
        Assert.Equal(new[] { "a", "a" }, waiting.Select(e => e.Items[0].Title));
    }

    [Fact]
    public void The_pool_counts_different_things_and_keeps_everyone_at_them()
    {
        var entries = new[] { Entry("event"), Entry("a"), Entry("event"), Entry("b"), Entry("event"), Entry("c"), Entry("a") };

        var pool = CommunityActivityWall.Pool(entries, topics: 2);

        Assert.Equal(new[] { "event", "a", "event", "event", "a" }, pool.Select(e => e.Items[0].Title));
    }

    [Fact]
    public void A_topic_is_the_section_and_the_first_items_address_or_title()
    {
        var link = Entry("x", Item("Post", null) with { Url = "https://blog.example/Post/" });
        var sameLink = Entry("x", Item("Other title", null) with { Url = "https://blog.example/post" });

        Assert.Equal(CommunityActivityWall.TopicOf(link), CommunityActivityWall.TopicOf(sameLink));
        Assert.Equal(CommunityActivityWall.TopicOf(Entry("Holiday Cheer")), CommunityActivityWall.TopicOf(Entry("holiday cheer ")));
        Assert.NotEqual(CommunityActivityWall.TopicOf(Entry("a")), CommunityActivityWall.TopicOf(Entry("b")));
    }

    [Theory]
    [InlineData(PlatformActivityGroups.Blog, "pink")]
    [InlineData(PlatformActivityGroups.PullRequests, "blue")]
    [InlineData("something-new", "smoke")]
    public void Colours_a_card_by_section(string group, string tone) =>
        Assert.Equal(tone, CommunityActivityWall.ToneOf(group));

    [Theory]
    [InlineData("activity", "activity")]
    [InlineData("my-block_2", "my-block_2")]
    [InlineData(null, "fallback")]
    [InlineData("", "fallback")]
    [InlineData("2fast", "fallback")]
    [InlineData("x{color:red}", "fallback")]
    [InlineData("a b", "fallback")]
    public void Only_uses_a_safe_block_id(string? anchor, string expected) =>
        Assert.Equal(expected, CommunityActivityWall.SafeAnchor(anchor, "fallback"));

    private static ProfileFeedEntry Entry(string title, params ProfileFeedItem[] items) => Entry(title, Person("Ada"), items);

    private static ProfileFeedEntry Entry(string title, ProfileFeedPerson person, params ProfileFeedItem[] items)
    {
        var list = items.Length > 0 ? items : [Item(title, null)];
        return new ProfileFeedEntry(person, PlatformActivityGroups.Blog, "blog", "published a blog post", new DateOnly(2026, 12, 7), list);
    }

    private static ProfileFeedPerson Person(string name) =>
        new(Guid.NewGuid(), name, $"/people/{name.ToLowerInvariant()}/", "/avatar.png");

    private static ProfileFeedItem Item(string title, string? image) =>
        new(Guid.Empty, title, PlatformActivityGroups.Blog, "blog", title, null, null, image, new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc));
}

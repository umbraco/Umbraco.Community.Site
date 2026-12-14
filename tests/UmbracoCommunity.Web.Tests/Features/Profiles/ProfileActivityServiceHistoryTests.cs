using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>The full activity history (see <see cref="ProfileHistory"/>): fetched in the background, merged on read.</summary>
public partial class ProfileActivityServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    /// <summary>Ten recent blog posts (as many as the profile asks for, so there may be more) and <paramref name="older"/> from years ago.</summary>
    private static FakeSyncClient BlogWithHistory(int older)
    {
        var recent = Enumerable.Range(0, 10).Select(i => Activity($"Recent {i}", $"https://blog.example/recent-{i}", Now.AddDays(-i))).ToList();
        var old = Enumerable.Range(0, older).Select(i => Activity($"Old {i}", $"https://blog.example/old-{i}", Now.AddYears(-3).AddDays(-i))).ToList();
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = recent;
        client.Older[PlatformActivityGroups.Blog] = [.. recent, .. old];
        return client;
    }

    private static AppCaches NewCaches() => new(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));

    [Fact]
    public async Task A_page_request_never_fetches_the_history_but_queues_a_fill()
    {
        var client = BlogWithHistory(older: 5);
        var queue = new ProfileHistoryFillQueue();
        var service = CreateService(client, historyQueue: queue);
        var enriched = await service.EnrichAsync(Profile);

        var full = await service.GetFullActivityAsync(enriched);

        Assert.Equal(new[] { PlatformActivityGroups.Blog }, enriched.PartialGroups);
        Assert.Same(enriched, full.Profile);
        Assert.True(full.IsFilling);
        Assert.True(queue.IsPending(Handle));
        Assert.Empty(client.PageRequests);
    }

    [Fact]
    public async Task A_bot_gets_the_held_items_and_queues_nothing()
    {
        var queue = new ProfileHistoryFillQueue();
        var service = CreateService(BlogWithHistory(older: 5), historyQueue: queue);
        var enriched = await service.EnrichAsync(Profile);

        var full = await service.GetFullActivityAsync(enriched, mayFill: false);

        Assert.Same(enriched, full.Profile);
        Assert.False(queue.IsPending(Handle));
    }

    [Fact]
    public async Task A_profile_that_holds_everything_needs_no_history()
    {
        var client = new FakeSyncClient { Profile = new PlatformProfile("p1", []) };
        client.Activities[PlatformActivityGroups.Blog] = [Activity("Only post", "https://blog.example/1", Now)];
        var queue = new ProfileHistoryFillQueue();
        var service = CreateService(client, historyQueue: queue);
        var enriched = await service.EnrichAsync(Profile);

        var full = await service.GetFullActivityAsync(enriched);

        Assert.Empty(enriched.PartialGroups);
        Assert.False(full.IsFilling);
        Assert.False(queue.IsPending(Handle));
    }

    [Fact]
    public async Task A_fill_follows_the_cursor_to_the_end_and_the_history_is_merged_with_the_held_items()
    {
        var client = BlogWithHistory(older: 230);
        var service = CreateService(client, historyQueue: new ProfileHistoryFillQueue());
        var enriched = await service.EnrichAsync(Profile);

        await service.FillHistoryAsync(Handle, ProfileHistory.GroupsToFill(enriched), CancellationToken.None);
        var full = await service.GetFullActivityAsync(enriched);

        Assert.Equal(3, client.PageRequests.Count);
        Assert.All(client.PageRequests, r => Assert.Equal(ProfileHistory.PageLimit, r.Limit));
        Assert.Equal(new string?[] { null, "100", "200" }, client.PageRequests.Select(r => r.Cursor));
        // Only what is older than the 12-month window (with a week's overlap) is asked for.
        Assert.All(client.PageRequests, r => Assert.True(r.To < DateOnly.FromDateTime(Now.UtcDateTime).AddMonths(-11)));
        Assert.False(full.IsFilling);
        Assert.Equal(240, full.Profile.BlogPosts.Count);
        Assert.Equal("Recent 0", full.Profile.BlogPosts[0].Title);
        Assert.Equal("Old 229", full.Profile.BlogPosts[^1].Title);
    }

    [Fact]
    public async Task Items_in_both_the_held_window_and_the_history_show_once()
    {
        var client = BlogWithHistory(older: 2);
        var service = CreateService(client);
        var enriched = await service.EnrichAsync(Profile);
        // The platform draws its "to" line only roughly: a held post comes back with the history too.
        var recent = client.Activities[PlatformActivityGroups.Blog][9];
        client.Older[PlatformActivityGroups.Blog] = [.. client.Older[PlatformActivityGroups.Blog], recent with { OccurredAt = Now.AddYears(-5) }];

        await service.FillHistoryAsync(Handle, ProfileHistory.GroupsToFill(enriched), CancellationToken.None);
        var full = await service.GetFullActivityAsync(enriched);

        Assert.Equal(12, full.Profile.BlogPosts.Count);
        Assert.Single(full.Profile.BlogPosts, p => p.ActivityId == recent.Id);
    }

    [Fact]
    public async Task A_fill_that_fails_part_way_keeps_what_it_fetched_briefly()
    {
        var client = BlogWithHistory(older: 150);
        client.OlderPagesFailAfter = 1;
        var caches = NewCaches();
        var service = CreateService(client, appCaches: caches);
        var enriched = await service.EnrichAsync(Profile);

        await service.FillHistoryAsync(Handle, ProfileHistory.GroupsToFill(enriched), CancellationToken.None);
        var full = await service.GetFullActivityAsync(enriched);

        Assert.Equal(110, full.Profile.BlogPosts.Count);
        var snapshot = Assert.IsType<ProfileHistorySnapshot>(caches.RuntimeCache.Get(ProfileActivityService.HistoryCacheKey(Handle)));
        Assert.False(snapshot.IsComplete);
        Assert.True(snapshot.FreshUntil < DateTimeOffset.UtcNow.AddHours(1));
    }

    [Fact]
    public async Task A_stale_history_is_still_used_while_a_new_one_is_queued()
    {
        var client = BlogWithHistory(older: 5);
        var caches = NewCaches();
        var queue = new ProfileHistoryFillQueue();
        var service = CreateService(client, historyQueue: queue, appCaches: caches);
        var enriched = await service.EnrichAsync(Profile);
        await service.FillHistoryAsync(Handle, ProfileHistory.GroupsToFill(enriched), CancellationToken.None);
        var key = ProfileActivityService.HistoryCacheKey(Handle);
        var stale = (ProfileHistorySnapshot)caches.RuntimeCache.Get(key)!;
        caches.RuntimeCache.Insert(key, () => stale with { FreshUntil = DateTimeOffset.UtcNow.AddMinutes(-1) }, ProfileHistory.KeptFor);

        var full = await service.GetFullActivityAsync(enriched);

        Assert.Equal(15, full.Profile.BlogPosts.Count);
        Assert.False(full.IsFilling);
        Assert.True(queue.IsPending(Handle));
    }

    [Fact]
    public async Task Clearing_the_caches_forgets_the_history()
    {
        var caches = NewCaches();
        var service = CreateService(BlogWithHistory(older: 5), appCaches: caches);
        var enriched = await service.EnrichAsync(Profile);
        await service.FillHistoryAsync(Handle, ProfileHistory.GroupsToFill(enriched), CancellationToken.None);

        ProfileActivityService.ClearCaches(caches.RuntimeCache, Handle);

        Assert.Null(caches.RuntimeCache.Get(ProfileActivityService.HistoryCacheKey(Handle)));
        Assert.Equal(10, (await service.GetFullActivityAsync(enriched)).Profile.BlogPosts.Count);
    }

    [Fact]
    public async Task Waiting_for_the_history_returns_it_once_the_fill_is_done()
    {
        var client = BlogWithHistory(older: 5);
        var queue = new ProfileHistoryFillQueue();
        var service = CreateService(client, historyQueue: queue);
        var enriched = await service.EnrichAsync(Profile);

        var waiting = service.WaitForFullActivityAsync(enriched, TimeSpan.FromSeconds(10));
        var request = await queue.ReadAsync(CancellationToken.None);
        await service.FillHistoryAsync(request.Handle, request.Groups, CancellationToken.None);
        queue.Complete(request.Handle);
        var full = await waiting;

        Assert.Equal(15, full.Profile.BlogPosts.Count);
        Assert.False(full.IsFilling);
    }

    [Fact]
    public void The_queue_takes_a_member_once_until_their_fill_is_done()
    {
        var queue = new ProfileHistoryFillQueue();
        var groups = new HashSet<string> { PlatformActivityGroups.Blog };

        var first = queue.Enqueue("Octocat", groups);
        var second = queue.Enqueue("octocat", groups);
        queue.Complete("octocat");

        Assert.Same(first, second);
        Assert.True(first.IsCompleted);
        Assert.False(queue.IsPending("octocat"));
    }

    [Fact]
    public void Merging_shows_an_event_once_as_its_most_notable_activity_and_a_codegarden_once()
    {
        var held = Profile with
        {
            Meetups = [new ProfileMeetup("Signed up", "Talk night", null, Now.AddYears(-1), "https://meetup.example/1", "a1")],
            EventsAttended = [new ProfileEventAttendance("Codegarden 2024", "In person", Now.AddYears(-1), "c1") { IsCodegarden = true }],
            PullRequests = [new ProfileGitHubItem("Fix", "https://github.com/umbraco/Umbraco-CMS/pull/1", "umbraco/Umbraco-CMS", Now, "pr1")],
        };
        var older = new ProfileHistorySnapshot(
            new HashSet<string> { PlatformActivityGroups.Meetups, ProfileActivityService.EventsGroup, PlatformActivityGroups.PullRequests },
            Now.AddHours(1),
            true)
        {
            Meetups =
            [
                new ProfileMeetup("Spoke at", "Talk night", null, Now.AddYears(-1).AddDays(-1), "https://meetup.example/1", "a2"),
                new ProfileMeetup("Signed up", "Old night", null, Now.AddYears(-4), "https://meetup.example/2", "a3"),
            ],
            EventsAttended = [new ProfileEventAttendance("Codegarden 2024", "Online", Now.AddYears(-1), "c2") { IsCodegarden = true }, new ProfileEventAttendance("Codegarden 2019", null, Now.AddYears(-6), "c3") { IsCodegarden = true }],
            PullRequests = [new ProfileGitHubItem("Fix", "https://github.com/umbraco/Umbraco-CMS/pull/1", "umbraco/Umbraco-CMS", Now, "pr1-again")],
        };

        var merged = ProfileHistory.Merge(held, older);

        Assert.Equal(new[] { "a2", "a3" }, merged.Meetups.Select(m => m.ActivityId));
        Assert.Equal(new[] { "c1", "c3" }, merged.EventsAttended.Select(c => c.ActivityId));
        Assert.Equal(new[] { "pr1" }, merged.PullRequests.Select(p => p.ActivityId));
    }

    [Fact]
    public void Merging_adds_older_talks_at_Umbracos_events_once()
    {
        var held = Profile with { EventTalks = [new ProfileEventTalk("New talk", "Spoke at Umbraco DK Festival 2026", Now.AddMonths(-1), "t1")] };
        var older = new ProfileHistorySnapshot(new HashSet<string> { ProfileActivityService.TalksGroup }, Now.AddHours(1), true)
        {
            EventTalks =
            [
                new ProfileEventTalk("New talk", "Spoke at Umbraco DK Festival 2026", Now.AddMonths(-1), "t1"),
                new ProfileEventTalk("Old talk", "Spoke at Codegarden 2022", Now.AddYears(-4), "t2"),
            ],
        };

        Assert.Equal(new[] { "t1", "t2" }, ProfileHistory.Merge(held, older).EventTalks.Select(t => t.ActivityId));
        Assert.Equal(new[] { "t1" }, ProfileHistory.Merge(held, older with { Groups = new HashSet<string>() }).EventTalks.Select(t => t.ActivityId));
    }

    [Fact]
    public void Merging_leaves_the_groups_the_history_does_not_cover_as_they_are()
    {
        var held = Profile with { BlogPosts = [new ProfileBlogPost("Mine", "https://blog.example/1", Now, null, null, "b1")] };
        var older = new ProfileHistorySnapshot(new HashSet<string> { PlatformActivityGroups.Videos }, Now.AddHours(1), true)
        {
            BlogPosts = [new ProfileBlogPost("Not asked for", "https://blog.example/2", Now.AddYears(-3), null, null, "b2")],
        };

        Assert.Equal(new[] { "b1" }, ProfileHistory.Merge(held, older).BlogPosts.Select(p => p.ActivityId));
    }
}

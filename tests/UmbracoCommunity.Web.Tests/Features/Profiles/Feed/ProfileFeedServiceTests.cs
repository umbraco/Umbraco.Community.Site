using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.BlogAnnouncements.Suppression;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Matching;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

/// <summary>
/// The community activity feed as it is read (<see cref="ProfileFeedService"/>) and stored (<see cref="ProfileFeedStore"/>):
/// every visibility rule is checked when reading, so changes take effect at once.
/// </summary>
public class ProfileFeedServiceTests : IDisposable
{
    private static readonly ProfileTenant Community = new(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly ProfileFeedStore _feedStore;
    private readonly HashSet<Guid> _suppressed = [];
    private readonly HashSet<string> _earlyAccess = new(StringComparer.OrdinalIgnoreCase);

    public ProfileFeedServiceTests()
    {
        using (var context = _database.CreateDbContext())
        {
            context.Database.Migrate();
        }

        _store = new MemberProfileStore(_database);
        _feedStore = new ProfileFeedStore(_database);
    }

    public void Dispose() => _database.Dispose();

    private ProfileFeedService CreateService()
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager
            .Setup(m => m.FindByNameAsync(It.IsAny<string>()))
            .ReturnsAsync((string name) => new MemberIdentityUser { UserName = name });
        memberManager
            .Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>()))
            .ReturnsAsync((MemberIdentityUser member) => _earlyAccess.Contains(member.UserName!)
                ? [ProfileAccessService.EarlyAccessGroupName]
                : ["Community Members"]);
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]);

        var suppressed = new Mock<ISuppressedBlogPosts>();
        suppressed.Setup(s => s.GetSuppressedPostIds()).Returns(() => _suppressed);

        return new ProfileFeedService(
            new VisibleProfilesService(_store, new MemberAreaAccess(memberManager.Object, contentQuery.Object, NullLogger<MemberAreaAccess>.Instance)),
            _feedStore,
            suppressed.Object,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
            new FixedTime(Now));
    }

    private async Task<Guid> AddProfileAsync(string handle, bool visible = true)
    {
        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, handle, handle);
        await _store.CompleteOnboardingAsync(memberKey);
        await _store.SetProfileVisibleAsync(memberKey, visible);
        return memberKey;
    }

    private static ProfileFeedItem Item(Guid member, string id, DateTimeOffset date, string group = PlatformActivityGroups.PullRequests, string? url = null) =>
        new(member, id, group, ProfileTimeline.IconKey(group), "Title " + id, url ?? $"https://example.com/{id}", null, null, date.UtcDateTime);

    private Task SyncAsync(Guid member, params ProfileFeedItem[] items) =>
        _feedStore.SyncMemberAsync(member, items, removeMissing: true, Now.UtcDateTime);

    private async Task<IReadOnlyList<string>> ShownIdsAsync(ProfileTenant? tenant = null) =>
        (await CreateService().GetPageAsync(tenant ?? Community, null, ProfileFeed.MaxPageSize))
            .Entries.SelectMany(e => e.Items).Select(i => i.ActivityId).ToList();

    [Fact]
    public async Task Shows_items_of_shown_profiles_linking_to_the_profile()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Item(ada, "pr-1", Now.AddHours(-1)));

        var page = await CreateService().GetPageAsync(Community, null, ProfileFeed.MaxPageSize);

        var entry = page.Entries.Should().ContainSingle().Subject;
        entry.Person.Name.Should().Be("ada");
        entry.Person.ProfileUrl.Should().Be("/profiles/ada/");
        entry.Summary.Should().Be("merged a pull request");
        page.NextBefore.Should().BeNull();
    }

    [Fact]
    public async Task Hidden_unfinished_and_deleted_profiles_are_not_shown()
    {
        var shown = await AddProfileAsync("shown");
        var hidden = await AddProfileAsync("hidden", visible: false);
        var deleted = await AddProfileAsync("deleted");
        var onboarding = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(onboarding, "onboarding", "onboarding");
        foreach (var (member, id) in new[] { (shown, "a"), (hidden, "b"), (deleted, "c"), (onboarding, "d") })
        {
            await SyncAsync(member, Item(member, id, Now.AddHours(-1)));
        }

        await _store.DeleteAsync(deleted);

        (await ShownIdsAsync()).Should().Equal("a");
    }

    [Fact]
    public async Task Hiding_a_profile_takes_its_items_out_at_once()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Item(ada, "pr-1", Now.AddHours(-1)));
        await _store.SetProfileVisibleAsync(ada, false);

        (await ShownIdsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_member_who_left_the_directory_is_not_in_the_feed()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Item(ada, "pr-1", Now.AddHours(-1)));
        await _store.SetListedInDirectoryAsync(ada, false);

        (await ShownIdsAsync()).Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, "/profiles/")]
    [InlineData(true, null)]
    public async Task A_tenant_that_does_not_show_profiles_has_an_empty_feed(bool showsEnrichedSections, string? profilePageUrl)
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Item(ada, "pr-1", Now.AddHours(-1)));

        (await ShownIdsAsync(new ProfileTenant(showsEnrichedSections, profilePageUrl, SignInEnabled: true))).Should().BeEmpty();
    }

    [Fact]
    public async Task While_sign_in_is_off_only_early_access_members_are_shown()
    {
        var ada = await AddProfileAsync("ada");
        var bo = await AddProfileAsync("bo");
        await SyncAsync(ada, Item(ada, "a", Now.AddHours(-1)));
        await SyncAsync(bo, Item(bo, "b", Now.AddHours(-2)));
        _earlyAccess.Add("bo");

        (await ShownIdsAsync(Community with { SignInEnabled = false })).Should().Equal("b");
    }

    [Fact]
    public async Task Hiding_a_section_or_an_item_takes_it_out_at_once()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada,
            Item(ada, "pr-1", Now.AddHours(-1)),
            Item(ada, "pr-2", Now.AddHours(-2)),
            Item(ada, "blog-1", Now.AddHours(-3), PlatformActivityGroups.Blog));

        await _store.SetDisplayChoicesAsync(ada, new ProfileDisplayChoices([], ["pr-2"], []));
        (await ShownIdsAsync()).Should().BeEquivalentTo("pr-1", "blog-1");

        await _store.SetDisplayChoicesAsync(ada, new ProfileDisplayChoices([PlatformActivityGroups.PullRequests], [], []));
        (await ShownIdsAsync()).Should().Equal("blog-1");
    }

    [Fact]
    public async Task Rejecting_a_source_takes_its_activity_out_at_once()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada,
            Item(ada, "blog-1", Now.AddHours(-1), PlatformActivityGroups.Blog, "https://not-ada.example/post"),
            Item(ada, "blog-2", Now.AddHours(-2), PlatformActivityGroups.Blog, "https://ada.example/post"));
        var profile = (await _store.GetByMemberKeyAsync(ada))!;

        await new ProfileMatchStore(_database).RecordMemberRejectionAsync(profile.Id, "https://not-ada.example/", Array.Empty<MatchSignal>());

        (await ShownIdsAsync()).Should().Equal("blog-2");
    }

    [Fact]
    public async Task Suppressed_blog_posts_are_not_shown()
    {
        var ada = await AddProfileAsync("ada");
        var postId = Guid.NewGuid();
        await SyncAsync(ada, Item(ada, postId.ToString(), Now.AddHours(-1), PlatformActivityGroups.Blog));
        _suppressed.Add(postId);

        (await ShownIdsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Activity_added_by_hand_goes_once_it_is_withdrawn()
    {
        var ada = await AddProfileAsync("ada");
        var profile = (await _store.GetByMemberKeyAsync(ada))!;
        int entryId;
        await using (var context = _database.CreateDbContext())
        {
            var entry = new MemberActivityEntryEntity
            {
                MemberProfileId = profile.Id,
                Kind = "talk",
                Title = "A talk",
                Url = "https://example.com/talk",
                DateUtc = Now.UtcDateTime.AddDays(-1),
                State = ActivityEntryState.Verified,
                CreatedUtc = Now.UtcDateTime,
            };
            context.MemberActivityEntries.Add(entry);
            await context.SaveChangesAsync();
            entryId = entry.Id;
        }

        await SyncAsync(ada, Item(ada, ProfileActivityEntry.ActivityId(entryId), Now.AddDays(-1), PlatformActivityGroups.Other));
        (await ShownIdsAsync()).Should().Equal(ProfileActivityEntry.ActivityId(entryId));

        await new MemberActivityEntryStore(_database).WithdrawAsync(profile.Id, entryId);
        (await ShownIdsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Items_dated_in_the_future_wait_for_their_day()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada,
            Item(ada, "meetup-next-week", Now.AddDays(7), PlatformActivityGroups.Meetups),
            Item(ada, "pr-1", Now.AddHours(-1)));

        (await ShownIdsAsync()).Should().Equal("pr-1");
    }

    [Fact]
    public async Task Pages_end_with_a_whole_day_and_load_more_carries_on_from_there()
    {
        var people = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            people.Add(await AddProfileAsync($"person{i}"));
        }

        // Four entries today, three yesterday, two the day before (one item each, by different people).
        for (var i = 0; i < 4; i++)
        {
            var items = new List<ProfileFeedItem> { Item(people[i], $"today-{i}", Now.AddHours(-1 - i)) };
            if (i < 3) items.Add(Item(people[i], $"yesterday-{i}", Now.AddDays(-1).AddHours(-i)));
            if (i < 2) items.Add(Item(people[i], $"before-{i}", Now.AddDays(-2).AddHours(-i)));
            await SyncAsync(people[i], [.. items]);
        }

        var service = CreateService();
        var first = await service.GetPageAsync(Community, null, pageSize: 5);

        // Five entries fill the page during yesterday, so all of yesterday is on it, and nothing of the day before.
        first.Entries.Select(e => e.Day).Distinct().Should().Equal(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 6));
        first.Entries.Should().HaveCount(7);
        first.NextBefore.Should().Be(new DateOnly(2026, 12, 6));

        var second = await service.GetPageAsync(Community, first.NextBefore, pageSize: 5);
        second.Entries.SelectMany(e => e.Items).Select(i => i.ActivityId).Should().BeEquivalentTo("before-0", "before-1");
        second.NextBefore.Should().BeNull();
    }

    [Fact]
    public async Task Same_kind_same_person_same_day_is_one_entry()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Enumerable.Range(1, 4).Select(i => Item(ada, $"pr-{i}", Now.AddHours(-i))).ToArray());

        var page = await CreateService().GetPageAsync(Community, null, ProfileFeed.MaxPageSize);

        page.Entries.Should().ContainSingle().Which.Summary.Should().Be("merged 4 pull requests");
    }

    [Fact]
    public async Task Syncing_adds_updates_and_removes_but_keeps_when_an_item_was_first_seen()
    {
        var ada = await AddProfileAsync("ada");
        var firstSeen = Now.UtcDateTime.AddDays(-1);
        (await _feedStore.SyncMemberAsync(ada, [Item(ada, "pr-1", Now.AddHours(-30)), Item(ada, "pr-2", Now.AddHours(-26))], true, firstSeen)).Should().Be(2);

        var renamed = Item(ada, "pr-1", Now.AddHours(-30)) with { Title = "Renamed" };
        (await _feedStore.SyncMemberAsync(ada, [renamed, Item(ada, "pr-3", Now.AddHours(-1))], true, Now.UtcDateTime)).Should().Be(1);

        await using var context = _database.CreateDbContext();
        var rows = await context.ProfileFeedItems.OrderBy(f => f.ActivityId).ToListAsync();
        rows.Select(r => r.ActivityId).Should().Equal("pr-1", "pr-3"); // pr-2 is newer than the oldest item still listed, so it's gone
        rows[0].Title.Should().Be("Renamed");
        rows[0].FirstSeenUtc.Should().Be(firstSeen);
    }

    [Fact]
    public async Task Syncing_without_the_platform_activity_removes_nothing()
    {
        var ada = await AddProfileAsync("ada");
        await SyncAsync(ada, Item(ada, "pr-1", Now.AddHours(-2)), Item(ada, "pr-2", Now.AddHours(-1)));

        await _feedStore.SyncMemberAsync(ada, [], removeMissing: false, Now.UtcDateTime);

        (await ShownIdsAsync()).Should().BeEquivalentTo("pr-1", "pr-2");
    }

    [Fact]
    public async Task Deleting_an_account_deletes_its_feed_items()
    {
        var ada = await AddProfileAsync("ada");
        var bo = await AddProfileAsync("bo");
        await SyncAsync(ada, Item(ada, "a", Now.AddHours(-1)));
        await SyncAsync(bo, Item(bo, "b", Now.AddHours(-1)));

        await _store.DeleteAsync(ada);

        await using var context = _database.CreateDbContext();
        (await context.ProfileFeedItems.Select(f => f.ActivityId).ToListAsync()).Should().Equal("b");
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}

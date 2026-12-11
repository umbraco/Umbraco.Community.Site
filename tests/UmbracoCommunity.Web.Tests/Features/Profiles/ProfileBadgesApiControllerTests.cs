using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.ForumBadges;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Tests.Features.Feeds.Calendar;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// Runs the badge choices end to end: read from a stubbed forum, saved through the API into the real store, then read
/// back through the profile provider as the profile hero shows them.
/// </summary>
public class ProfileBadgesApiControllerTests : IDisposable
{
    private const string Handle = "octocat";

    // The member's forum username differs from their GitHub handle, as it can in real life.
    private const string ForumUser = "octo-forum";
    private const string ForumLink = "https://Forum.Umbraco.com/u/octo-forum/summary?tab=badges#top";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly Guid _memberKey = Guid.NewGuid();
    private readonly List<Uri> _requests = [];

    // What the forum answers: the made-up badge list unless a test says otherwise.
    private Func<HttpResponseMessage> _forum = () => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(ForumBadgeClientTests.UserBadgesJson),
    };

    public ProfileBadgesApiControllerTests()
    {
        _store = new MemberProfileStore(_database);
    }

    public void Dispose() => _database.Dispose();

    private async Task CreateProfileAsync(Guid memberKey, string handle, bool completeOnboarding = true, string? forumLink = ForumLink)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        await _store.GetOrStartOnboardingAsync(memberKey, handle, handle);
        if (completeOnboarding)
        {
            await _store.CompleteOnboardingAsync(memberKey);
        }

        if (forumLink != null)
        {
            await _store.AddFeedAsync(memberKey, "Forum", forumLink);
        }
    }

    // A fresh client (and so a fresh cache) per call, so a test can change what the forum answers.
    private ForumBadgeService CreateBadgeService() =>
        new(ForumBadgeClientTests.CreateClient(new StubHandler(request =>
        {
            _requests.Add(request.RequestUri!);
            return _forum();
        })), TestImageProxy.Create());

    private ProfileBadgesApiController CreateController(bool signedIn = true)
    {
        var member = signedIn ? new MemberIdentityUser { Key = _memberKey, UserName = Handle } : null;
        var memberManager = new Mock<IMemberManager>();
        memberManager.Setup(m => m.GetCurrentMemberAsync()).ReturnsAsync(member);
        return new ProfileBadgesApiController(memberManager.Object, _store, CreateBadgeService());
    }

    private MemberProfileDataProvider CreateProvider() => new(
        _store,
        new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<Umbraco.Cms.Core.Media.IImageUrlGenerator>()),
        TestImageProxy.Create(),
        CreateBadgeService());

    private static T Body<T>(IActionResult result) => Assert.IsType<T>(Assert.IsType<OkObjectResult>(result).Value);

    private static string? Error(IActionResult result, int status)
    {
        var objectResult = Assert.IsAssignableFrom<ObjectResult>(result);
        Assert.Equal(status, objectResult.StatusCode);
        return objectResult.Value?.GetType().GetProperty("error")?.GetValue(objectResult.Value) as string;
    }

    [Fact]
    public async Task Lists_the_forum_badges_of_the_user_in_the_members_forum_link()
    {
        await CreateProfileAsync(_memberKey, Handle);

        var body = Body<ProfileBadgesResponse>(await CreateController().Get(default));

        Assert.Equal(new[] { new Uri("https://forum.umbraco.com/user-badges/octo-forum.json") }, _requests);
        Assert.Equal("ok", body.Status);
        Assert.Equal(ForumUser, body.ForumUsername);
        Assert.Equal("https://forum.umbraco.com/u/octo-forum", body.ForumProfileUrl);
        Assert.Equal(ForumBadgeService.MaxShown, body.MaxShown);
        Assert.Equal(new[] { "Umbraco MVP", "Great Topic", "Member", "Nice Reply" }, body.Badges.Select(b => b.Name));
        Assert.NotEmpty(body.Badges);
        Assert.All(body.Badges, b => Assert.True(!b.Shown));
        Assert.Empty(body.ShownIds);

        var mvp = body.Badges[0];
        // Pictures only ever load from this site.
        Assert.StartsWith("/api/feed-submission/image-proxy?token=", mvp.IconUrl);
        Assert.Equal("https://forum.umbraco.com/badges/107/umbraco-mvp", mvp.Url);
        Assert.Null(body.Badges.Single(b => b.Name == "Member").IconUrl);
    }

    [Fact]
    public async Task Saves_the_chosen_badges_dropping_ones_the_member_does_not_hold()
    {
        await CreateProfileAsync(_memberKey, Handle);

        var body = Body<ProfileBadgesResponse>(await CreateController().Update(new UpdateProfileBadgesRequest([107, 999, 2, 107, 9]), default));

        Assert.Equal(new[] { 107, 2 }, body.ShownIds);
        Assert.Equal(new[] { 107, 2 }, body.Badges.Where(b => b.Shown).Select(b => b.Id));
        Assert.Equal(new[] { 107, 2 }.Order(), (await _store.GetByMemberKeyAsync(_memberKey))!.ShownForumBadgeIds.Order());

        var again = Body<ProfileBadgesResponse>(await CreateController().Get(default));
        Assert.Equal(new[] { 107, 2 }, again.ShownIds);
    }

    [Fact]
    public async Task An_empty_choice_shows_none()
    {
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [107]);

        var body = Body<ProfileBadgesResponse>(await CreateController().Update(new UpdateProfileBadgesRequest(null), default));

        Assert.Empty(body.ShownIds);
        Assert.Empty((await _store.GetByMemberKeyAsync(_memberKey))!.ShownForumBadgeIds);
    }

    [Fact]
    public async Task More_badges_than_the_cap_are_refused()
    {
        // Ten badges the member holds.
        var ids = Enumerable.Range(1, ForumBadgeService.MaxShown + 2).ToList();
        var json = $$"""
            {
              "badges": [ {{string.Join(",", ids.Select(i => $$"""{ "id": {{i}}, "name": "Badge {{i}}", "badge_type_id": 3 }"""))}} ],
              "badge_types": [ { "id": 3, "name": "Bronze", "sort_order": 7 } ],
              "user_badges": [ {{string.Join(",", ids.Select(i => $$"""{ "badge_id": {{i}} }"""))}} ]
            }
            """;
        _forum = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
        await CreateProfileAsync(_memberKey, Handle);

        var result = await CreateController().Update(new UpdateProfileBadgesRequest(ids), default);

        Assert.Contains($"up to {ForumBadgeService.MaxShown} badges", Error(result, StatusCodes.Status400BadRequest));
        Assert.Empty((await _store.GetByMemberKeyAsync(_memberKey))!.ShownForumBadgeIds);

        var allowed = await CreateController().Update(new UpdateProfileBadgesRequest(ids.Take(ForumBadgeService.MaxShown).ToList()), default);
        Assert.Equal(ForumBadgeService.MaxShown, Body<ProfileBadgesResponse>(allowed).ShownIds.Count());
    }

    [Fact]
    public async Task Only_changes_the_signed_in_members_own_choice()
    {
        var otherKey = Guid.NewGuid();
        await CreateProfileAsync(otherKey, "someone-else");
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(otherKey, [5]);

        await CreateController().Update(new UpdateProfileBadgesRequest([107]), default);

        Assert.Equal(new[] { 5 }, (await _store.GetByMemberKeyAsync(otherKey))!.ShownForumBadgeIds);
        Assert.Equal(new[] { 107 }, (await _store.GetByMemberKeyAsync(_memberKey))!.ShownForumBadgeIds);
        Assert.NotEmpty(_requests);
        Assert.All(_requests, u => Assert.True(u.AbsolutePath == "/user-badges/octo-forum.json"));
    }

    [Fact]
    public async Task A_member_without_a_forum_link_is_told_to_add_one_and_the_GitHub_handle_is_never_tried()
    {
        await CreateProfileAsync(_memberKey, Handle, forumLink: null);
        await _store.AddFeedAsync(_memberKey, "Blog", "https://octo.example");

        var body = Body<ProfileBadgesResponse>(await CreateController().Get(default));
        Assert.Equal("noForumLink", body.Status);
        Assert.Null(body.ForumUsername);
        Assert.Null(body.ForumProfileUrl);
        Assert.Empty(body.Badges);

        var result = await CreateController().Update(new UpdateProfileBadgesRequest([107]), default);
        Assert.Contains("Feeds & links", Error(result, StatusCodes.Status400BadRequest));
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_changed_forum_link_only_shows_chosen_badges_the_new_user_holds()
    {
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [107, 2]);
        var link = (await _store.GetActiveFeedsAsync(_memberKey)).Single();

        // The new account only holds badge 2.
        await _store.UpdateFeedAsync(_memberKey, link.Id, "Forum", "https://forum.umbraco.com/u/someone-new", null);
        _forum = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""
                { "badges": [ { "id": 2, "name": "Member", "badge_type_id": 3 } ],
                  "badge_types": [ { "id": 3, "name": "Bronze", "sort_order": 7 } ],
                  "user_badges": [ { "badge_id": 2 } ] }
                """),
        };

        var body = Body<ProfileBadgesResponse>(await CreateController().Get(default));

        Assert.Equal(new[] { new Uri("https://forum.umbraco.com/user-badges/someone-new.json") }, _requests);
        Assert.Equal(new[] { 2 }, body.ShownIds);
        await _store.SetProfileVisibleAsync(_memberKey, true);
        Assert.Equal(new[] { "Member" }, (await CreateProvider().GetProfileAsync(Handle))!.Badges.Select(b => b.Name));
    }

    [Fact]
    public async Task A_member_with_no_forum_account_gets_not_found_and_cannot_save()
    {
        _forum = () => new HttpResponseMessage(HttpStatusCode.NotFound);
        await CreateProfileAsync(_memberKey, Handle);

        var body = Body<ProfileBadgesResponse>(await CreateController().Get(default));
        Assert.Equal("notFound", body.Status);
        Assert.Empty(body.Badges);

        var result = await CreateController().Update(new UpdateProfileBadgesRequest([107]), default);
        Assert.Contains("couldn't find that user on the forum", Error(result, StatusCodes.Status400BadRequest));
    }

    [Fact]
    public async Task An_unreachable_forum_is_reported_and_nothing_is_saved()
    {
        _forum = () => throw new HttpRequestException("down");
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [107]);

        Assert.Equal("unavailable", Body<ProfileBadgesResponse>(await CreateController().Get(default)).Status);

        var result = await CreateController().Update(new UpdateProfileBadgesRequest([]), default);
        Assert.Contains("couldn't reach the forum", Error(result, StatusCodes.Status503ServiceUnavailable));
        Assert.Equal(new[] { 107 }, (await _store.GetByMemberKeyAsync(_memberKey))!.ShownForumBadgeIds);
    }

    [Fact]
    public async Task Signed_out_is_unauthorized()
    {
        await CreateProfileAsync(_memberKey, Handle);

        Assert.IsType<UnauthorizedResult>(await CreateController(signedIn: false).Get(default));
        Assert.IsType<UnauthorizedResult>(await CreateController(signedIn: false).Update(new UpdateProfileBadgesRequest([107]), default));
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task A_member_who_has_not_finished_onboarding_is_refused()
    {
        await CreateProfileAsync(_memberKey, Handle, completeOnboarding: false);

        Assert.Equal("Finish setting up your profile first.", Error(await CreateController().Get(default), StatusCodes.Status400BadRequest));
        Assert.Equal("Finish setting up your profile first.", Error(await CreateController().Update(new UpdateProfileBadgesRequest([107]), default), StatusCodes.Status400BadRequest));
    }

    [Fact]
    public async Task The_profile_shows_the_chosen_badges_the_member_still_holds()
    {
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [2, 107, 12345]);
        await _store.SetProfileVisibleAsync(_memberKey, true);

        var provider = CreateProvider();

        var profile = await provider.GetProfileAsync(Handle);

        Assert.Equal(new (string, string?)[] { ("Umbraco MVP", "Gold"), ("Member", "Bronze") }, profile!.Badges.Select(b => (b.Name, b.BadgeType)));
        Assert.StartsWith("/api/feed-submission/image-proxy?token=", profile.Badges[0].IconUrl);
        Assert.Null(profile.Badges[1].IconUrl);
        Assert.Equal(new[] { "https://forum.umbraco.com/badges/107/umbraco-mvp", "https://forum.umbraco.com/badges/2/member" }, profile.Badges.Select(b => b.Url));
    }

    [Fact]
    public async Task The_profile_leaves_the_badges_out_when_the_forum_cannot_be_reached()
    {
        _forum = () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [107]);
        await _store.SetProfileVisibleAsync(_memberKey, true);

        var provider = CreateProvider();

        var profile = await provider.GetProfileAsync(Handle);

        Assert.NotNull(profile);
        Assert.Empty(profile!.Badges);
    }

    [Fact]
    public async Task The_profile_shows_no_badges_once_the_forum_link_is_removed()
    {
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetShownForumBadgesAsync(_memberKey, [107]);
        await _store.SetProfileVisibleAsync(_memberKey, true);
        await _store.RemoveFeedAsync(_memberKey, (await _store.GetActiveFeedsAsync(_memberKey)).Single().Id, null);

        Assert.Empty((await CreateProvider().GetProfileAsync(Handle))!.Badges);
        Assert.Empty(_requests);
    }

    [Fact]
    public async Task The_profile_does_not_ask_the_forum_when_no_badges_are_chosen()
    {
        await CreateProfileAsync(_memberKey, Handle);
        await _store.SetProfileVisibleAsync(_memberKey, true);

        Assert.Empty((await CreateProvider().GetProfileAsync(Handle))!.Badges);
        Assert.Empty(_requests);
    }
}

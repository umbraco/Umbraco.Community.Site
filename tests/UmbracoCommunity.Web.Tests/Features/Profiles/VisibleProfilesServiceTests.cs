using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.ProfileDirectory;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// The shared "visible profiles for this tenant" rule (<see cref="VisibleProfilesService"/>), used by the profile
/// directory, and the directory's search, MVP filter and paging (<see cref="ProfileDirectoryService"/>).
/// </summary>
public class VisibleProfilesServiceTests : IDisposable
{
    private static readonly ProfileTenant Community = new(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly Mock<IMemberManager> _memberManager = new();
    private readonly HashSet<string> _earlyAccess = new(StringComparer.OrdinalIgnoreCase);

    public VisibleProfilesServiceTests()
    {
        _store = new MemberProfileStore(_database);
        _memberManager
            .Setup(m => m.FindByNameAsync(It.IsAny<string>()))
            .ReturnsAsync((string name) => new MemberIdentityUser { UserName = name });
        _memberManager
            .Setup(m => m.GetRolesAsync(It.IsAny<MemberIdentityUser>()))
            .ReturnsAsync((MemberIdentityUser member) => _earlyAccess.Contains(member.UserName!)
                ? [ProfileAccessService.EarlyAccessGroupName]
                : ["Community Members"]);
    }

    public void Dispose() => _database.Dispose();

    private VisibleProfilesService CreateService()
    {
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]); // no tenant has member sign-in switched on
        return new VisibleProfilesService(_store, new MemberAreaAccess(_memberManager.Object, contentQuery.Object, NullLogger<MemberAreaAccess>.Instance));
    }

    private ProfileDirectoryService CreateDirectory(params MvpYear[] mvpYears)
    {
        var mvpData = new Mock<IMvpDataService>();
        mvpData.Setup(m => m.GetAll()).Returns(mvpYears);
        return new ProfileDirectoryService(
            CreateService(),
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
            mvpData.Object);
    }

    private async Task<Guid> AddProfileAsync(string handle, string name, bool visible = true, bool completed = true, string? headline = null)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, handle, name);
        if (completed)
        {
            await _store.CompleteOnboardingAsync(memberKey);
        }

        await _store.UpdateDisplayNameAsync(memberKey, name);
        if (headline != null)
        {
            await _store.UpdateHeadlineAsync(memberKey, headline);
        }

        if (visible)
        {
            await _store.SetProfileVisibleAsync(memberKey, true);
        }

        return memberKey;
    }

    private static IEnumerable<string> Handles(IEnumerable<VisibleProfile> profiles) => profiles.Select(p => p.Handle);

    [Fact]
    public async Task Lists_only_shown_profiles_that_finished_onboarding()
    {
        await AddProfileAsync("shown", "Shown");
        await AddProfileAsync("hidden", "Hidden", visible: false);
        await AddProfileAsync("onboarding", "Onboarding", completed: false);

        var profiles = await CreateService().ListAsync(Community);

        Assert.Equal(new[] { "shown" }, Handles(profiles));
    }

    [Fact]
    public async Task Hiding_a_profile_takes_it_out_at_once()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        await _store.SetProfileVisibleAsync(memberKey, false);

        Assert.Empty(await CreateService().ListAsync(Community));
    }

    [Fact]
    public async Task A_deleted_account_is_not_listed()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        await AddProfileAsync("hubot", "Hubot");
        await _store.DeleteAsync(memberKey);

        Assert.Equal(new[] { "hubot" }, Handles(await CreateService().ListAsync(Community)));
    }

    [Theory]
    [InlineData(false, "/profiles/")] // the tenant hasn't opened the profile sections to everyone
    [InlineData(true, null)] // another tenant, without a profile page (e.g. Codegarden)
    [InlineData(false, null)]
    public async Task A_tenant_that_does_not_show_profiles_lists_none(bool showsEnrichedSections, string? profilePageUrl)
    {
        await AddProfileAsync("octocat", "The Octocat");
        var tenant = new ProfileTenant(showsEnrichedSections, profilePageUrl, SignInEnabled: true);

        Assert.Empty(await CreateService().ListAsync(tenant));
        Assert.Equal(0, (await CreateDirectory().GetPageAsync(tenant, ProfileDirectoryQuery.Parse(null, null))).Total);
    }

    [Fact]
    public async Task While_sign_in_is_off_only_early_access_members_are_listed()
    {
        await AddProfileAsync("early", "Early");
        await AddProfileAsync("closed", "Closed");
        _earlyAccess.Add("early");
        var signInOff = Community with { SignInEnabled = false };

        Assert.Equal(new[] { "early" }, Handles(await CreateService().ListAsync(signInOff)));
        Assert.Equal(1, (await CreateDirectory().GetPageAsync(signInOff, ProfileDirectoryQuery.Parse(null, null))).Total);

        // With sign-in on, the member area is open to everyone.
        Assert.Equal(new[] { "early", "closed" }.Order(), Handles(await CreateService().ListAsync(Community)).Order());
    }

    [Fact]
    public async Task Profiles_are_ordered_by_name()
    {
        await AddProfileAsync("zed", "Zoë");
        await AddProfileAsync("anna", "anna");
        await AddProfileAsync("bob", "Émile");

        var profiles = await CreateService().ListAsync(Community);

        Assert.Equal(new[] { "anna", "Émile", "Zoë" }, profiles.Select(p => p.Name));
    }

    [Fact]
    public async Task Returns_what_a_list_of_profiles_shows()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat", headline: "Mascot at GitHub");
        await _store.ChangeSlugAsync(memberKey, "the-octocat");

        var profile = (await CreateService().ListAsync(Community)).Single();

        Assert.Equivalent(new
        {
            MemberKey = memberKey,
            Handle = "octocat",
            Slug = "the-octocat",
            Name = "The Octocat",
            Headline = "Mascot at GitHub",
            AvatarMediaKey = (Guid?)null,
        }, profile);
        Assert.Equal("/profiles/the-octocat/", Community.ProfileUrl(profile.Slug));
    }

    [Theory]
    [InlineData("octo", "octocat")] // name
    [InlineData("OCTOCAT", "octocat")] // case
    [InlineData("mascot", "octocat")] // headline
    [InlineData("hubot-2", "hubot")] // address
    [InlineData("@hubot", "hubot")] // GitHub handle, with an @
    [InlineData("the mascot", "octocat")] // every word must match
    public async Task Searches_name_address_handle_and_headline(string search, string expected)
    {
        await AddProfileAsync("octocat", "The Octocat", headline: "Mascot at GitHub");
        var hubot = await AddProfileAsync("hubot", "Robot friend");
        await _store.ChangeSlugAsync(hubot, "hubot-2");

        Assert.Equal(new[] { expected }, Handles(await CreateService().ListAsync(Community, search)));
    }

    [Fact]
    public async Task A_search_does_not_find_hidden_profiles_or_a_name_the_member_replaced()
    {
        await AddProfileAsync("hidden", "Hidden Person", visible: false);
        var renamed = await AddProfileAsync("renamed", "Old Name");
        await _store.UpdateDisplayNameAsync(renamed, "New Name");

        Assert.Empty(await CreateService().ListAsync(Community, "hidden"));
        Assert.Empty(await CreateService().ListAsync(Community, "old"));
        Assert.Equal(new[] { "renamed" }, Handles(await CreateService().ListAsync(Community, "new")));
    }

    [Fact]
    public async Task The_directory_lists_everyone_and_marks_past_and_current_MVPs()
    {
        await AddProfileAsync("current", "Current MVP");
        await AddProfileAsync("past", "Past MVP");
        await AddProfileAsync("never", "Never MVP");
        var directory = CreateDirectory(
            new MvpYear(2025, [new MvpMember("Past", false, "", null, "past")]),
            new MvpYear(2026, [new MvpMember("Current", false, "", null, "current")]));

        var page = await directory.GetPageAsync(Community, ProfileDirectoryQuery.Parse(null, null));

        Assert.Equal(3, page.Total);
        var cards = page.Cards.ToDictionary(c => c.Name);
        Assert.True(cards["Current MVP"].IsCurrentMvp);
        Assert.Equal(new[] { 2026 }, cards["Current MVP"].MvpYears);
        Assert.False(cards["Past MVP"].IsCurrentMvp);
        Assert.Equal(new[] { 2025 }, cards["Past MVP"].MvpYears);
        Assert.Empty(cards["Never MVP"].MvpYears);
        Assert.Equal("/profiles/current/", cards["Current MVP"].ProfileUrl);
        Assert.Equal("https://github.com/current.png?size=128", cards["Current MVP"].AvatarUrl);
    }

    [Fact]
    public async Task The_directory_pages_its_results_and_keeps_the_page_in_range()
    {
        for (var i = 0; i < ProfileDirectoryService.PageSize + 2; i++)
        {
            await AddProfileAsync($"member{i:00}", $"Member {i:00}");
        }

        var directory = CreateDirectory();

        var second = await directory.GetPageAsync(Community, ProfileDirectoryQuery.Parse(null, "2"));
        Assert.Equivalent(new { Total = ProfileDirectoryService.PageSize + 2, Page = 2, PageCount = 2 }, second);
        Assert.Equal(new[] { "Member 24", "Member 25" }, second.Cards.Select(c => c.Name));

        var beyond = await directory.GetPageAsync(Community, ProfileDirectoryQuery.Parse(null, "9"));
        Assert.Equal(2, beyond.Page);
    }

    [Fact]
    public async Task A_member_can_stay_out_of_the_directory_while_their_profile_stays_public()
    {
        var unlisted = await AddProfileAsync("private", "Private Person");
        await AddProfileAsync("listed", "Listed Person");
        Assert.True(await _store.SetListedInDirectoryAsync(unlisted, false));

        // The shared rule still lists the public profile...
        Assert.Equal(new[] { "private", "listed" }.Order(), Handles(await CreateService().ListAsync(Community)).Order());

        // ...but the directory leaves it out, from the cards and the count, also when searched for.
        var page = await CreateDirectory().GetPageAsync(Community, ProfileDirectoryQuery.Parse(null, null));
        Assert.Equal(1, page.Total);
        Assert.Equal(new[] { "Listed Person" }, page.Cards.Select(c => c.Name));
        Assert.Equal(0, (await CreateDirectory().GetPageAsync(Community, ProfileDirectoryQuery.Parse("private", null))).Total);

        await _store.SetListedInDirectoryAsync(unlisted, true);
        Assert.Equal(2, (await CreateDirectory().GetPageAsync(Community, ProfileDirectoryQuery.Parse(null, null))).Total);
    }

    [Fact]
    public async Task Profiles_are_listed_in_the_directory_by_default()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");

        Assert.True((await _store.GetByMemberKeyAsync(memberKey))!.IsListedInDirectory);
        Assert.False(await _store.SetListedInDirectoryAsync(Guid.NewGuid(), false));
    }

    [Theory]
    [InlineData(null, null, "", 1)]
    [InlineData("  ada  ", "3", "ada", 3)]
    [InlineData("ada", "-2", "ada", 1)]
    [InlineData("ada", "x", "ada", 1)]
    public void Parses_the_query(string? q, string? page, string search, int pageNumber)
    {
        Assert.Equal(new ProfileDirectoryQuery(search, pageNumber), ProfileDirectoryQuery.Parse(q, page));
    }

    [Fact]
    public void Page_links_keep_the_search()
    {
        var query = ProfileDirectoryQuery.Parse("ada lovelace", "2");

        Assert.Equal("q=ada%20lovelace", query.QueryString(1));
        Assert.Equal("q=ada%20lovelace&page=3", query.QueryString(3));
        Assert.Empty(ProfileDirectoryQuery.Parse(null, null).QueryString(1));
    }

    [Fact]
    public void A_long_search_is_cut_short()
    {
        Assert.Equal(ProfileDirectoryQuery.MaxSearchLength, ProfileDirectoryQuery.Parse(new string('a', 500), null).Search.Length);
        Assert.Equal(VisibleProfilesService.MaxSearchWords, VisibleProfilesService.SearchWords("a b c d e f g").Count());
    }
}

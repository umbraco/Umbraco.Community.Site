using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services.Navigation;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.RichTextLinks;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>The profiles the rich text editor's profile picker offers (<see cref="RichTextProfilePickerService"/>).</summary>
public class RichTextProfilePickerServiceTests : IDisposable
{
    private static readonly ProfileTenant Community = new(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);
    private static readonly ProfileTenant Codegarden = new(ShowsEnrichedSections: false, ProfilePageUrl: null, SignInEnabled: true);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;

    public RichTextProfilePickerServiceTests() => _store = new MemberProfileStore(_database);

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Finds_public_listed_profiles_by_name_with_their_headline()
    {
        await AddProfileAsync("janedoe", "Jane Doe", headline: "Package author");
        await AddProfileAsync("joebloggs", "Joe Bloggs");

        var results = await CreateService().SearchAsync(Community, "jane");

        Assert.True(results.ListsProfiles);
        var profile = Assert.Single(results.Profiles);
        Assert.Equal("Jane Doe", profile.Name);
        Assert.Equal("Package author", profile.Headline);
        Assert.Equal(ProfileAvatarUrlResolver.GitHubAvatarUrl("janedoe", RichTextProfilePickerService.AvatarSize), profile.AvatarUrl);
    }

    [Fact]
    public async Task Leaves_out_hidden_profiles_and_those_not_in_the_directory()
    {
        await AddProfileAsync("shown", "Jane Shown");
        await AddProfileAsync("hidden", "Jane Hidden", visible: false);
        await AddProfileAsync("unlisted", "Jane Unlisted", listed: false);

        var results = await CreateService().SearchAsync(Community, "jane");

        Assert.Equal(["Jane Shown"], results.Profiles.Select(p => p.Name));
    }

    [Fact]
    public async Task Returns_nothing_for_an_empty_search()
    {
        await AddProfileAsync("janedoe", "Jane Doe");

        var results = await CreateService().SearchAsync(Community, "  ");

        Assert.True(results.ListsProfiles);
        Assert.Empty(results.Profiles);
    }

    [Fact]
    public async Task Says_when_the_site_does_not_show_profiles()
    {
        await AddProfileAsync("janedoe", "Jane Doe");

        Assert.False((await CreateService().SearchAsync(Codegarden, "jane")).ListsProfiles);
        Assert.False((await CreateService().SearchAsync(null, "jane")).ListsProfiles);
    }

    [Fact]
    public async Task Returns_at_most_the_maximum_number_of_profiles()
    {
        for (var i = 0; i < RichTextProfilePickerService.MaxResults + 3; i++)
        {
            await AddProfileAsync($"jane{i}", $"Jane {i}");
        }

        var results = await CreateService().SearchAsync(Community, "jane");

        Assert.Equal(RichTextProfilePickerService.MaxResults, results.Profiles.Count);
    }

    [Fact]
    public async Task Gets_a_linked_profile_only_while_it_may_be_linked()
    {
        var listed = await AddProfileAsync("janedoe", "Jane Doe");
        var unlisted = await AddProfileAsync("joebloggs", "Joe Bloggs", listed: false);
        var service = CreateService();

        Assert.Equal("Jane Doe", (await service.GetAsync(Community, listed))?.Name);
        Assert.Null(await service.GetAsync(Community, unlisted));
        Assert.Null(await service.GetAsync(Codegarden, listed));
    }

    private RichTextProfilePickerService CreateService()
    {
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]);
        var visible = new VisibleProfilesService(
            _store,
            new MemberAreaAccess(Mock.Of<IMemberManager>(), contentQuery.Object, NullLogger<MemberAreaAccess>.Instance));

        return new RichTextProfilePickerService(
            visible,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
            Mock.Of<IDocumentNavigationQueryService>(),
            Mock.Of<IPublishedContentCache>(),
            Mock.Of<IPublishedUrlProvider>());
    }

    private async Task<Guid> AddProfileAsync(string handle, string name, bool visible = true, bool listed = true, string? headline = null)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, handle, name);
        await _store.CompleteOnboardingAsync(memberKey);
        await _store.UpdateDisplayNameAsync(memberKey, name);
        if (headline != null)
        {
            await _store.UpdateHeadlineAsync(memberKey, headline);
        }

        await _store.SetProfileVisibleAsync(memberKey, visible);
        await _store.SetListedInDirectoryAsync(memberKey, listed);
        return memberKey;
    }
}

using Examine;
using Examine.Lucene;
using Examine.Lucene.Directories;
using Examine.Lucene.Providers;
using Lucene.Net.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Search;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Search;

/// <summary>
/// Profiles in the site search: the index (<see cref="CommunityProfilesIndex"/>, a real in-memory Lucene index here),
/// keeping it current (<see cref="CommunityProfilesIndexer"/>) and who may be found (<see cref="ProfileSearchService"/>).
/// </summary>
public class ProfileSearchTests : IDisposable
{
    private static readonly ProfileTenant Community = new(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly Mock<IMemberManager> _memberManager = new();
    private readonly HashSet<string> _earlyAccess = new(StringComparer.OrdinalIgnoreCase);
    private readonly LuceneIndex _index;
    private readonly IDisposable _synchronous;
    private readonly Mock<IExamineManager> _examineManager = new();

    public ProfileSearchTests()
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

        var options = new LuceneDirectoryIndexOptions
        {
            DirectoryFactory = new GenericDirectoryFactory(_ => new RAMDirectory()),
        };
        new ConfigureCommunityProfilesIndexOptions().Configure(CommunityProfilesIndex.IndexName, options);
        var monitor = new Mock<IOptionsMonitor<LuceneDirectoryIndexOptions>>();
        monitor.Setup(m => m.Get(CommunityProfilesIndex.IndexName)).Returns(options);
        _index = new LuceneIndex(NullLoggerFactory.Instance, CommunityProfilesIndex.IndexName, monitor.Object);
        _synchronous = _index.WithThreadingMode(IndexThreadingMode.Synchronous);

        IIndex? found = _index;
        _examineManager.Setup(m => m.TryGetIndex(CommunityProfilesIndex.IndexName, out found)).Returns(true);
    }

    public void Dispose()
    {
        _synchronous.Dispose();
        _index.Dispose();
        _database.Dispose();
    }

    private CommunityProfilesIndexer CreateIndexer() =>
        new(_examineManager.Object, _store, NullLogger<CommunityProfilesIndexer>.Instance);

    private ProfileSearchService CreateSearch()
    {
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]); // no tenant has member sign-in switched on
        var visible = new VisibleProfilesService(_store, new MemberAreaAccess(_memberManager.Object, contentQuery.Object, NullLogger<MemberAreaAccess>.Instance));
        return new ProfileSearchService(
            _examineManager.Object,
            Mock.Of<IPublishedUrlProvider>(),
            visible,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
            NullLogger<ProfileSearchService>.Instance);
    }

    private async Task<Guid> AddProfileAsync(string handle, string name, bool visible = true, string? headline = null)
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

        if (visible)
        {
            await _store.SetProfileVisibleAsync(memberKey, true);
        }

        return memberKey;
    }

    private Task<IReadOnlyList<ProfileSearchResult>> SearchAsync(string query, ProfileTenant? tenant = null, bool isCommunitySite = true) =>
        CreateSearch().SearchAsync(isCommunitySite, tenant ?? Community, query, max: 6, CancellationToken.None);

    private static IEnumerable<string> Names(IEnumerable<ProfileSearchResult> results) => results.Select(r => r.Name);

    [Fact]
    public void A_value_set_holds_only_the_name_keyed_by_the_member_key()
    {
        var memberKey = Guid.NewGuid();
        var profile = new VisibleProfile(memberKey, "octocat", "octo", "The Octocat", "Mascot at GitHub", null, DateTime.UtcNow);

        var valueSet = CommunityProfilesIndex.BuildValueSets([profile]).Single();

        Assert.Equal(memberKey.ToString(), valueSet.Id);
        Assert.Equal(CommunityProfilesIndex.Category, valueSet.Category);
        Assert.Equal(new[] { CommunityProfilesIndex.FieldName }, valueSet.Values.Keys);
        Assert.Equal(new[] { "The Octocat" }, valueSet.Values[CommunityProfilesIndex.FieldName]);
    }

    [Fact]
    public void Profiles_kept_out_of_the_directory_are_not_indexed()
    {
        var profile = new VisibleProfile(Guid.NewGuid(), "octocat", "octocat", "The Octocat", null, null, DateTime.UtcNow, IsListedInDirectory: false);

        Assert.Empty(CommunityProfilesIndex.BuildValueSets([profile]));
    }

    [Theory]
    [InlineData("José García")]
    [InlineData("jose")] // accents folded
    [InlineData("garcia")]
    [InlineData("gar")] // the start of a word
    [InlineData("Garcai")] // a small typo
    public async Task Finds_a_profile_by_its_name(string query)
    {
        await AddProfileAsync("jgarcia", "José García");
        await AddProfileAsync("hubot", "Hubot");
        await CreateIndexer().RebuildAsync();

        Assert.Equal(new[] { "José García" }, Names(await SearchAsync(query)));
    }

    [Theory]
    [InlineData("hubber42")] // GitHub handle
    [InlineData("umbraco")] // headline
    public async Task Does_not_match_the_handle_or_headline(string query)
    {
        await AddProfileAsync("hubber42", "José García", headline: "Umbraco developer");
        await CreateIndexer().RebuildAsync();

        Assert.Empty(await SearchAsync(query));
    }

    [Fact]
    public async Task A_result_links_to_the_profile_with_its_headline()
    {
        await AddProfileAsync("octocat", "The Octocat", headline: "Mascot at GitHub");
        await CreateIndexer().RebuildAsync();

        var byName = (await SearchAsync("the octocat")).Single();

        Assert.Equal("/profiles/octocat/", byName.ProfileUrl);
        Assert.Equal("Mascot at GitHub", byName.Headline);
        Assert.False(string.IsNullOrEmpty(byName.AvatarUrl));
    }

    [Fact]
    public async Task Only_on_the_community_site()
    {
        await AddProfileAsync("octocat", "The Octocat");
        await CreateIndexer().RebuildAsync();

        Assert.Empty(await SearchAsync("the octocat", isCommunitySite: false));
    }

    [Theory]
    [InlineData(false, "/profiles/")] // the tenant hasn't opened the profile sections to everyone
    [InlineData(true, null)] // no profile page
    public async Task Not_when_the_tenant_does_not_show_profiles(bool showsEnrichedSections, string? profilePageUrl)
    {
        await AddProfileAsync("octocat", "The Octocat");
        await CreateIndexer().RebuildAsync();

        Assert.Empty(await SearchAsync("the octocat", new ProfileTenant(showsEnrichedSections, profilePageUrl, SignInEnabled: true)));
    }

    [Fact]
    public async Task A_hidden_profile_is_never_indexed()
    {
        await AddProfileAsync("octocat", "The Octocat", visible: false);
        await CreateIndexer().RebuildAsync();

        Assert.Empty(await SearchAsync("the octocat"));
    }

    [Fact]
    public async Task Hiding_a_profile_takes_it_out_of_search_before_the_index_changes()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        await CreateIndexer().RebuildAsync();

        await _store.SetProfileVisibleAsync(memberKey, false); // e.g. on another server: this index still has it

        Assert.Empty(await SearchAsync("the octocat"));
    }

    [Fact]
    public async Task A_deleted_account_is_not_found()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        await CreateIndexer().RebuildAsync();

        await _store.DeleteAsync(memberKey);

        Assert.Empty(await SearchAsync("the octocat"));
    }

    [Fact]
    public async Task Leaving_the_directory_takes_a_profile_out_of_search()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        await CreateIndexer().RebuildAsync();

        await _store.SetListedInDirectoryAsync(memberKey, false);

        Assert.Empty(await SearchAsync("the octocat"));
    }

    [Fact]
    public async Task While_sign_in_is_off_only_early_access_members_are_found()
    {
        await AddProfileAsync("octocat", "The Octocat");
        await AddProfileAsync("hubot", "Hubot Octobot");
        _earlyAccess.Add("hubot");
        await CreateIndexer().RebuildAsync();

        var closed = Community with { SignInEnabled = false };

        Assert.Equal(new[] { "Hubot Octobot" }, Names(await SearchAsync("octocat octobot", closed)));
    }

    [Fact]
    public async Task Refreshing_a_member_picks_up_a_new_name_and_a_hidden_profile()
    {
        var memberKey = await AddProfileAsync("octocat", "The Octocat");
        var indexer = CreateIndexer();
        await indexer.RebuildAsync();

        await _store.UpdateDisplayNameAsync(memberKey, "Mona Lisa");
        await indexer.RefreshAsync(memberKey);

        Assert.Equal(new[] { "Mona Lisa" }, Names(await SearchAsync("mona")));
        Assert.Empty(await SearchAsync("the octocat"));

        await _store.SetProfileVisibleAsync(memberKey, false);
        await indexer.RefreshAsync(memberKey);

        Assert.Empty(CommunityProfilesIndex.FindMemberKeys(_index.Searcher, "mona", 10));
    }

    [Fact]
    public async Task Best_matches_come_first_and_at_most_max_are_returned()
    {
        await AddProfileAsync("a", "Anna Smith");
        await AddProfileAsync("b", "Anna");
        for (var i = 0; i < 8; i++)
        {
            await AddProfileAsync($"x{i}", $"Annabel {i}");
        }

        await CreateIndexer().RebuildAsync();

        var results = await SearchAsync("anna");

        Assert.Equal(6, results.Count());
        Assert.Equal("Anna", results[0].Name);
    }

    [Fact]
    public void ForLog_puts_the_query_on_one_line_and_caps_its_length()
    {
        Assert.Equal("anna  FAKE ENTRY", ProfileSearchService.ForLog("anna\r\nFAKE ENTRY"));
        Assert.Equal(new string('a', 200) + "…", ProfileSearchService.ForLog(new string('a', 250)));
        Assert.Equal("Sebastiaan", ProfileSearchService.ForLog("Sebastiaan"));
    }
}

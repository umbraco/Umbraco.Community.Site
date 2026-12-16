using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

/// <summary>What one run of <see cref="ProfileFeedJob"/> stores for a member, from their activity as the profile reads it.</summary>
public class ProfileFeedJobTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private readonly MemberProfilesTestDatabase _database = new();
    private readonly Mock<IProfileSyncClient> _client = new();
    private readonly Dictionary<string, IReadOnlyList<PlatformActivity>> _activities = new();
    private readonly VisibleProfile _ada = new(Guid.NewGuid(), "ada", "ada", "Ada", null, null, DateTime.UtcNow);

    public ProfileFeedJobTests()
    {
        using (var context = _database.CreateDbContext())
        {
            context.Database.Migrate();
        }

        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("p1", []));
        _client.Setup(c => c.GetActivitiesAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string group, int _, CancellationToken _) => _activities.GetValueOrDefault(group, []));
        _client.Setup(c => c.GetActivitiesSinceAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateOnly>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string group, DateOnly _, int _, CancellationToken _) => _activities.GetValueOrDefault(group, []));
    }

    public void Dispose() => _database.Dispose();

    // A new service each run, as each job run has its own scope; the activity cache is per service here.
    private ProfileActivityService CreateActivityService()
    {
        var caches = new AppCaches(new ObjectCacheAppCache(), NoAppCache.Instance, new IsolatedCaches(_ => NoAppCache.Instance));
        var mvp = new Mock<IMvpDataService>();
        mvp.Setup(m => m.GetAll()).Returns([]);
        return new ProfileActivityService(
            _client.Object,
            new ProfileActivityEntryService(
                new MemberActivityEntryStore(_database),
                _client.Object,
                new ProfileActivityImageStore(new InMemoryMediaFileSystem().FileSystem, NullLogger<ProfileActivityImageStore>.Instance),
                caches,
                NullLogger<ProfileActivityEntryService>.Instance),
            new ProfileMatchStore(_database),
            mvp.Object,
            caches,
            Mock.Of<IOptionsMonitor<ProfileActivityOptions>>(o => o.CurrentValue == new ProfileActivityOptions { AiCrossPostCheck = false }),
            NullLogger<ProfileActivityService>.Instance);
    }

    private static PlatformActivity PullRequest(string id, int number, DateTimeOffset at) =>
        new(id, "github:pullrequest:merged", "github", $"Pull request {number}", $"https://github.com/umbraco/Umbraco-CMS/pull/{number}", null, null, at);

    private async Task<IReadOnlyList<string>> StoredIdsAsync()
    {
        await using var context = _database.CreateDbContext();
        return await context.ProfileFeedItems.OrderBy(f => f.ActivityId).Select(f => f.ActivityId).ToListAsync();
    }

    private Task<int> RunAsync(VisibleProfile? profile = null, Func<Guid, Task<bool>>? isInHqGroup = null) =>
        ProfileFeedJob.SyncProfileAsync(
            CreateActivityService(), new ProfileFeedStore(_database), profile ?? _ada, Now.UtcDateTime,
            profileStore: new MemberProfileStore(_database), isInHqGroup: isInHqGroup);

    private async Task<bool> IsTeammateAsync()
    {
        await using var context = _database.CreateDbContext();
        return await context.MemberProfiles.Where(p => p.MemberKey == _ada.MemberKey).Select(p => p.IsTeammate).SingleAsync();
    }

    [Fact]
    public async Task New_activity_is_stored_in_one_run_and_removed_activity_goes_in_the_next()
    {
        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-2)), PullRequest("pr-2", 2, Now.AddDays(-1))];
        Assert.Equal(2, await RunAsync());
        Assert.Equal(new[] { "pr-1", "pr-2" }, await StoredIdsAsync());

        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-2)), PullRequest("pr-3", 3, Now.AddHours(-1))];
        Assert.Equal(1, await RunAsync());
        Assert.Equal(new[] { "pr-1", "pr-3" }, await StoredIdsAsync());
    }

    [Fact]
    public async Task Records_whether_the_platform_marks_the_member_as_an_HQ_teammate()
    {
        await new MemberProfileStore(_database).GetOrStartOnboardingAsync(_ada.MemberKey, "ada", "Ada");
        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("p1", []) { IsTeammate = true });

        await RunAsync();
        Assert.True(await IsTeammateAsync());

        // The platform being down says nothing about where someone works.
        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("simulated"));
        await RunAsync(_ada with { IsTeammate = true });
        Assert.True(await IsTeammateAsync());

        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PlatformProfile("p1", []));
        await RunAsync(_ada with { IsTeammate = true });
        Assert.False(await IsTeammateAsync());
    }

    [Fact]
    public async Task A_member_in_the_Umbraco_HQ_group_is_HQ_whatever_the_platform_says()
    {
        await new MemberProfileStore(_database).GetOrStartOnboardingAsync(_ada.MemberKey, "ada", "Ada");

        await RunAsync(isInHqGroup: _ => Task.FromResult(true));
        Assert.True(await IsTeammateAsync());

        // Taken out of the group, and the platform doesn't know them as a teammate either.
        await RunAsync(_ada with { IsTeammate = true }, isInHqGroup: _ => Task.FromResult(false));
        Assert.False(await IsTeammateAsync());
    }

    [Fact]
    public async Task A_group_that_cannot_be_read_keeps_what_was_known()
    {
        await new MemberProfileStore(_database).GetOrStartOnboardingAsync(_ada.MemberKey, "ada", "Ada");
        await new MemberProfileStore(_database).SetTeammateAsync(_ada.MemberKey, true);

        await RunAsync(_ada with { IsTeammate = true }, isInHqGroup: _ => throw new InvalidOperationException("simulated"));

        Assert.True(await IsTeammateAsync());
    }

    [Fact]
    public async Task Nothing_is_removed_while_the_platform_is_down()
    {
        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-1))];
        await RunAsync();

        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("simulated"));
        Assert.Equal(0, await RunAsync());

        Assert.Equal(new[] { "pr-1" }, await StoredIdsAsync());
    }
}

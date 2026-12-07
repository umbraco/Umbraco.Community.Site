using FluentAssertions;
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

    private Task<int> RunAsync() =>
        ProfileFeedJob.SyncProfileAsync(CreateActivityService(), new ProfileFeedStore(_database), _ada, Now.UtcDateTime);

    [Fact]
    public async Task New_activity_is_stored_in_one_run_and_removed_activity_goes_in_the_next()
    {
        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-2)), PullRequest("pr-2", 2, Now.AddDays(-1))];
        (await RunAsync()).Should().Be(2);
        (await StoredIdsAsync()).Should().Equal("pr-1", "pr-2");

        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-2)), PullRequest("pr-3", 3, Now.AddHours(-1))];
        (await RunAsync()).Should().Be(1);
        (await StoredIdsAsync()).Should().Equal("pr-1", "pr-3");
    }

    [Fact]
    public async Task Nothing_is_removed_while_the_platform_is_down()
    {
        _activities[PlatformActivityGroups.PullRequests] = [PullRequest("pr-1", 1, Now.AddDays(-1))];
        await RunAsync();

        _client.Setup(c => c.FindProfileAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("simulated"));
        (await RunAsync()).Should().Be(0);

        (await StoredIdsAsync()).Should().Equal("pr-1");
    }
}

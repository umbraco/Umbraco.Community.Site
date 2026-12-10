using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

internal sealed class TestOptionsMonitor<T> : IOptionsMonitor<T>
{
    public TestOptionsMonitor(T value) => CurrentValue = value;

    public T CurrentValue { get; set; }

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener) => null;
}

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

internal static class SeasonCardTestProfiles
{
    public static CommunityProfile Profile(
        string handle = "octocat",
        string displayName = "The Octocat",
        string? headline = "Developer advocate",
        string? bio = "Loves packages and meetups.") =>
        new(
            Handle: handle,
            PlatformId: null,
            Identity: new ProfileIdentity(
                DisplayName: displayName,
                Headline: headline,
                Bio: bio,
                AvatarUrl: $"https://github.com/{handle}.png",
                Location: null,
                Pronouns: null,
                IsMvp: false,
                MvpYears: [],
                GitHubHandle: handle,
                YouTubeChannelUrl: null,
                SocialLinks: [],
                HasCustomAvatar: false),
            BlogPosts: [],
            Videos: [],
            ForumPosts: [],
            Packages: [],
            Talks: [],
            Badges: [],
            SocialPosts: [],
            Meetups: []);
}

/// <summary>
/// A SQLite database in a temporary file for <c>MemberProfilesDbContext</c>, with a connection per context, so
/// requests running at the same time each get their own connection (unlike the shared in-memory one).
/// </summary>
internal sealed class SeasonCardTestDatabase : IDbContextFactory<MemberProfilesDbContext>, IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"season-cards-{Guid.NewGuid():N}.db");

    public MemberProfilesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<MemberProfilesDbContext>()
            .UseSqlite($"Data Source={_path};Default Timeout=30", sqlite => sqlite.MigrationsAssembly("UmbracoCommunity.Web"))
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning))
            .Options);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_path);
        }
        catch (IOException)
        {
            // A leftover temporary file is harmless.
        }
    }
}

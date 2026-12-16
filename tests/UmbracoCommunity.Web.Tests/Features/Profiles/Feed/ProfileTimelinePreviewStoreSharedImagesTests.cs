using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

public sealed class ProfileTimelinePreviewStoreSharedImagesTests : IDisposable
{
    private readonly MemberProfilesTestDatabase _database = new();
    private readonly ProfileTimelinePreviewStore _store;

    public ProfileTimelinePreviewStoreSharedImagesTests()
    {
        using (var context = _database.CreateDbContext())
        {
            context.Database.Migrate();
        }

        _store = new ProfileTimelinePreviewStore(_database);
    }

    public void Dispose() => _database.Dispose();

    [Fact]
    public async Task Lists_the_share_images_many_pages_have_in_common()
    {
        for (var i = 0; i < 3; i++)
        {
            await _store.SaveAsync($"https://forum.example/t/{i}", "https://forum.example/logo.png", null);
        }

        await _store.SaveAsync("https://blog.example/a", "https://blog.example/a.png", null);
        await _store.SaveAsync("https://blog.example/b", "https://blog.example/default.png", null);
        await _store.SaveAsync("https://blog.example/c", "https://blog.example/default.png", null);

        var shared = await _store.ListSharedImagesAsync(minPages: 3);

        Assert.Equal(new[] { "https://forum.example/logo.png" }, shared);
    }
}

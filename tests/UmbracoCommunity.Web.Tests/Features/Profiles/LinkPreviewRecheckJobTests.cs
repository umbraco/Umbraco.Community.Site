using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>Links that couldn't be loaded when they were added are read again once a day, a batch at a time.</summary>
public class LinkPreviewRecheckJobTests : IDisposable
{
    // Address literals need no DNS lookup, so these tests never touch the network.
    private const string Host = "https://93.184.216.34/";

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;
    private readonly List<Uri> _requests = [];
    private Func<HttpRequestMessage, HttpResponseMessage> _respond = _ => Html("<head><title>Back again</title></head>");

    public LinkPreviewRecheckJobTests() => _store = new MemberProfileStore(_database);

    public void Dispose() => _database.Dispose();

    private static HttpResponseMessage Html(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private LinkPreviewRecheckJob CreateJob()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_store);
        services.AddSingleton(new LinkPreviewService(
            new LinkPreviewHttpClient(new HttpClient(new StubHandler(request =>
            {
                _requests.Add(request.RequestUri!);
                return _respond(request);
            }))),
            NullLogger<LinkPreviewService>.Instance));
        return new LinkPreviewRecheckJob(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<LinkPreviewRecheckJob>.Instance);
    }

    private async Task<int> AddFeedAsync(string path, LinkPreview preview, DateTime? checkedUtc)
    {
        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, "octocat" + path.Length, "Octo");
        var feed = await _store.AddFeedAsync(memberKey, "blog", Host + path, preview);
        await using var context = _database.CreateDbContext();
        var entity = await context.MemberFeeds.SingleAsync(f => f.Id == feed!.Id);
        entity.PreviewCheckedUtc = checkedUtc;
        await context.SaveChangesAsync();
        return entity.Id;
    }

    private async Task<Web.Features.Profiles.Data.Entities.MemberFeedEntity> FeedAsync(int id)
    {
        await using var context = _database.CreateDbContext();
        return await context.MemberFeeds.AsNoTracking().SingleAsync(f => f.Id == id);
    }

    private async Task MigrateAsync()
    {
        await using var context = _database.CreateDbContext();
        await context.Database.MigrateAsync();
    }

    [Fact]
    public async Task An_unreachable_link_checked_over_a_day_ago_is_read_again_and_stored()
    {
        await MigrateAsync();
        var id = await AddFeedAsync("a", LinkPreview.Unreachable, DateTime.UtcNow.AddDays(-2));

        await CreateJob().RunJobAsync(CancellationToken.None);

        var feed = await FeedAsync(id);
        Assert.Equal(LinkPreviewStatus.Available, feed.PreviewStatus);
        Assert.Equal("Back again", feed.PreviewTitle);
        Assert.NotNull(feed.PreviewCheckedUtc);
        Assert.Equal(DateTime.UtcNow, feed.PreviewCheckedUtc.Value, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Recently_checked_reachable_and_removed_links_are_left_alone()
    {
        await MigrateAsync();
        var recent = await AddFeedAsync("recent", LinkPreview.Unreachable, DateTime.UtcNow.AddHours(-2));
        await AddFeedAsync("fine", new LinkPreview(LinkPreviewStatus.Available, "Fine", null, null), DateTime.UtcNow.AddDays(-5));
        var removed = await AddFeedAsync("removed", LinkPreview.Unreachable, DateTime.UtcNow.AddDays(-5));
        await using (var context = _database.CreateDbContext())
        {
            (await context.MemberFeeds.SingleAsync(f => f.Id == removed)).IsRemoved = true;
            await context.SaveChangesAsync();
        }

        await CreateJob().RunJobAsync(CancellationToken.None);

        Assert.Empty(_requests);
        Assert.Equal(LinkPreviewStatus.Unreachable, (await FeedAsync(recent)).PreviewStatus);
    }

    [Fact]
    public async Task A_link_that_is_still_unreachable_gets_a_new_check_time_so_it_waits_another_day()
    {
        await MigrateAsync();
        _respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var id = await AddFeedAsync("down", LinkPreview.Unreachable, DateTime.UtcNow.AddDays(-3));

        await CreateJob().RunJobAsync(CancellationToken.None);

        var feed = await FeedAsync(id);
        Assert.Equal(LinkPreviewStatus.Unreachable, feed.PreviewStatus);
        Assert.NotNull(feed.PreviewCheckedUtc);
        Assert.Equal(DateTime.UtcNow, feed.PreviewCheckedUtc.Value, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task At_most_one_batch_is_read_per_run_longest_unchecked_first()
    {
        await MigrateAsync();
        var ids = new List<int>();
        for (var i = 0; i < LinkPreviewRecheckJob.BatchSize + 2; i++)
        {
            ids.Add(await AddFeedAsync(new string('x', i + 1), LinkPreview.Unreachable, DateTime.UtcNow.AddDays(-2).AddMinutes(-i)));
        }

        await CreateJob().RunJobAsync(CancellationToken.None);

        Assert.Equal(LinkPreviewRecheckJob.BatchSize, _requests.Count);
        Assert.Equal(LinkPreviewStatus.Unreachable, (await FeedAsync(ids[0])).PreviewStatus); // it was checked most recently
        Assert.Equal(LinkPreviewStatus.Available, (await FeedAsync(ids[^1])).PreviewStatus);
    }

    [Fact]
    public async Task A_link_whose_address_changed_meanwhile_keeps_its_new_preview()
    {
        await MigrateAsync();
        var id = await AddFeedAsync("old", LinkPreview.Unreachable, DateTime.UtcNow.AddDays(-2));

        Assert.False(await _store.RefreshFeedPreviewAsync(id, Host + "other", new LinkPreview(LinkPreviewStatus.Available, "x", null, null)));
        Assert.Equal(LinkPreviewStatus.Unreachable, (await FeedAsync(id)).PreviewStatus);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}

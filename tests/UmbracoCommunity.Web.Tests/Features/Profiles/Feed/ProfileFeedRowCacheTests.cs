using Microsoft.Extensions.Logging.Abstractions;
using UmbracoCommunity.Web.Features.Profiles.Feed;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles.Feed;

/// <summary>
/// <see cref="ProfileFeedRowCache"/>: one read at a time per key, stale rows served while refreshing and after a failed read.
/// </summary>
public class ProfileFeedRowCacheTests
{
    private readonly MovableTime _time = new(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
    private readonly ProfileFeedRowCache _cache;

    public ProfileFeedRowCacheTests() => _cache = new ProfileFeedRowCache(_time, NullLogger<ProfileFeedRowCache>.Instance);

    private static IReadOnlyList<ProfileFeedRow> Rows(params int[] ids) =>
        [.. ids.Select(id => new ProfileFeedRow(id, new ProfileFeedItem(Guid.Empty, $"a-{id}", "pullrequests", "pr", "Title", null, null, null, DateTime.UtcNow)))];

    [Fact]
    public async Task Requests_that_arrive_during_a_read_share_it()
    {
        var reads = 0;
        var gate = new TaskCompletionSource<IReadOnlyList<ProfileFeedRow>>();
        Task<IReadOnlyList<ProfileFeedRow>> Read(CancellationToken _)
        {
            Interlocked.Increment(ref reads);
            return gate.Task;
        }

        var first = _cache.GetAsync("*", Read);
        var second = _cache.GetAsync("*", Read);
        gate.SetResult(Rows(1));

        Assert.Same(await first, await second);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task Fresh_rows_are_not_read_again_and_keys_are_kept_apart()
    {
        var reads = 0;
        Task<IReadOnlyList<ProfileFeedRow>> Read(CancellationToken _)
        {
            reads++;
            return Task.FromResult(Rows(reads));
        }

        var all = await _cache.GetAsync("*", Read);
        Assert.Same(all, await _cache.GetAsync("*", Read));
        Assert.NotSame(all, await _cache.GetAsync("blog", Read));
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task Stale_rows_are_served_while_they_are_read_again()
    {
        var old = await _cache.GetAsync("*", _ => Task.FromResult(Rows(1)));
        _time.Advance(ProfileFeedRowCache.FreshFor);

        var gate = new TaskCompletionSource<IReadOnlyList<ProfileFeedRow>>();
        Assert.Same(old, await _cache.GetAsync("*", _ => gate.Task));

        var fresh = Rows(2);
        gate.SetResult(fresh);
        await WaitUntil(async () => ReferenceEquals(fresh, await _cache.GetAsync("*", _ => throw new InvalidOperationException("read again"))));
    }

    [Fact]
    public async Task A_failed_read_keeps_the_stale_rows_for_a_while()
    {
        var old = await _cache.GetAsync("*", _ => Task.FromResult(Rows(1)));
        _time.Advance(ProfileFeedRowCache.FreshFor);

        var attempts = 0;
        Task<IReadOnlyList<ProfileFeedRow>> Fail(CancellationToken _)
        {
            attempts++;
            return Task.FromException<IReadOnlyList<ProfileFeedRow>>(new TimeoutException());
        }

        Assert.Same(old, await _cache.GetAsync("*", Fail));
        await WaitUntil(() => Task.FromResult(attempts == 1));
        await Task.Delay(50);
        Assert.Same(old, await _cache.GetAsync("*", Fail));
        Assert.Equal(1, attempts);

        _time.Advance(ProfileFeedRowCache.RetryAfter);
        var fresh = Rows(3);
        await _cache.GetAsync("*", _ => Task.FromResult(fresh));
        await WaitUntil(async () => ReferenceEquals(fresh, await _cache.GetAsync("*", _ => throw new InvalidOperationException("read again"))));
    }

    [Fact]
    public async Task A_failed_first_read_throws_and_the_next_request_tries_again()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => _cache.GetAsync("*", _ => Task.FromException<IReadOnlyList<ProfileFeedRow>>(new TimeoutException())));

        var rows = Rows(1);
        Assert.Same(rows, await _cache.GetAsync("*", _ => Task.FromResult(rows)));
    }

    private static async Task WaitUntil(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 100; i++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail("Timed out waiting");
    }

    private sealed class MovableTime(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}

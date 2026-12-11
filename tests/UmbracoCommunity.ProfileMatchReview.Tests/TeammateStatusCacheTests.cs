using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using UmbracoCommunity.ProfileMatchReview.CommunityStats;
using Xunit;

namespace UmbracoCommunity.ProfileMatchReview.Tests;

public class TeammateStatusCacheTests : IDisposable
{
    private readonly MemoryCache _memoryCache = new(new MemoryCacheOptions());
    private readonly FakeLookup _lookup = new();

    public void Dispose() => _memoryCache.Dispose();

    private TeammateStatusCache Create(TimeSpan? budget = null, int maxConcurrent = 4) =>
        new(
            _memoryCache,
            _lookup,
            Mock.Of<IHostApplicationLifetime>(l => l.ApplicationStopping == CancellationToken.None),
            NullLogger<TeammateStatusCache>.Instance,
            new TeammateStatusCacheOptions
            {
                RequestBudget = budget ?? TimeSpan.FromSeconds(5),
                LookupTimeout = TimeSpan.FromSeconds(5),
                MaxConcurrentLookups = maxConcurrent,
            });

    [Fact]
    public async Task Answers_come_from_the_platform_and_are_kept()
    {
        _lookup.Teammates.Add("hq-person");
        var cache = Create();

        var first = await cache.GetAsync(["HQ-Person", "community-person"]);
        var second = await cache.GetAsync(["hq-person", "community-person"]);

        Assert.Equal(TeammateCheck.Teammate, first["hq-person"]);
        Assert.Equal(TeammateCheck.NotTeammate, first["community-person"]);
        Assert.Equal(TeammateCheck.Teammate, second["HQ-PERSON"]);
        Assert.Equal(1, _lookup.CallsFor("hq-person"));
        Assert.Equal(1, _lookup.CallsFor("community-person"));
    }

    [Fact]
    public async Task A_failed_lookup_is_unknown_and_not_retried_straight_away()
    {
        _lookup.Failing.Add("broken");
        var cache = Create();

        var first = await cache.GetAsync(["broken"]);
        var second = await cache.GetAsync(["broken"]);

        Assert.Equal(TeammateCheck.Failed, first["broken"]);
        Assert.Equal(TeammateCheck.Failed, second["broken"]);
        Assert.Equal(1, _lookup.CallsFor("broken"));
    }

    [Fact]
    public async Task A_slow_lookup_is_pending_then_answered_on_a_later_request()
    {
        var release = new TaskCompletionSource();
        _lookup.Gate = release.Task;
        _lookup.Teammates.Add("slow");
        var cache = Create(budget: TimeSpan.FromMilliseconds(100));

        var first = await cache.GetAsync(["slow"]);
        Assert.Equal(TeammateCheck.Pending, first["slow"]);

        // The lookup carries on after the request has given up on it, and a later request finds its answer.
        release.SetResult();
        var later = TeammateCheck.Pending;
        for (var i = 0; i < 50 && later == TeammateCheck.Pending; i++)
        {
            later = (await cache.GetAsync(["slow"]))["slow"];
        }

        Assert.Equal(TeammateCheck.Teammate, later);
        Assert.Equal(1, _lookup.CallsFor("slow"));
    }

    [Fact]
    public async Task Lookups_run_a_few_at_a_time()
    {
        var cache = Create(maxConcurrent: 2);

        await cache.GetAsync(Enumerable.Range(1, 10).Select(i => $"member-{i}"));

        Assert.Equal(10, _lookup.Completed);
        Assert.True(_lookup.MaxRunning <= 2, $"{_lookup.MaxRunning} lookups ran at once");
    }

    private sealed class FakeLookup : ITeammateLookup
    {
        private readonly ConcurrentDictionary<string, int> _calls = new(StringComparer.OrdinalIgnoreCase);
        private int _running;
        private int _maxRunning;
        private int _completed;

        public HashSet<string> Teammates { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> Failing { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task Gate { get; set; } = Task.CompletedTask;

        public int MaxRunning => _maxRunning;

        public int Completed => _completed;

        public int CallsFor(string handle) => _calls.GetValueOrDefault(handle);

        public async Task<bool> IsTeammateAsync(string handle, CancellationToken ct)
        {
            _calls.AddOrUpdate(handle, 1, (_, n) => n + 1);
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _maxRunning, running);
            try
            {
                await Gate;
                await Task.Delay(10, ct);
                if (Failing.Contains(handle))
                {
                    throw new HttpRequestException("Platform down");
                }

                return Teammates.Contains(handle);
            }
            finally
            {
                Interlocked.Decrement(ref _running);
                Interlocked.Increment(ref _completed);
            }
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
        }
    }
}

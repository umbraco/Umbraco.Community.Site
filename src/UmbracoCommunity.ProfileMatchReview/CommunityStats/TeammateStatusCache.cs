using System.Collections.Concurrent;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// The content platform's "is a teammate" answer per GitHub handle, for the Community stats dashboard. Answers are kept
/// in memory (<see cref="TeammateStatusCacheOptions.AnswerLifetime"/>, failures <see cref="TeammateStatusCacheOptions.FailureLifetime"/>),
/// so the platform is asked about each member about once a day. Missing answers are looked up a few at a time
/// (<see cref="TeammateStatusCacheOptions.MaxConcurrentLookups"/>, shared by all requests, one lookup per handle at a
/// time); a request waits for them at most <see cref="TeammateStatusCacheOptions.RequestBudget"/> and reports the rest as
/// <see cref="TeammateCheck.Pending"/>. Lookups aren't tied to the request, so they finish in the background and the
/// next request (a refresh) finds their answers. They stop only when the site shuts down.
/// </summary>
public sealed class TeammateStatusCache
{
    private const string CacheKeyPrefix = "CommunityStats:Teammate:";

    private readonly IMemoryCache _cache;
    private readonly ITeammateLookup _lookup;
    private readonly ILogger<TeammateStatusCache> _logger;
    private readonly TeammateStatusCacheOptions _options;
    private readonly CancellationToken _stopping;
    private readonly SemaphoreSlim _gate;
    private readonly ConcurrentDictionary<string, Lazy<Task>> _inFlight = new(StringComparer.Ordinal);

    public TeammateStatusCache(
        IMemoryCache cache,
        ITeammateLookup lookup,
        IHostApplicationLifetime lifetime,
        ILogger<TeammateStatusCache> logger)
        : this(cache, lookup, lifetime, logger, new TeammateStatusCacheOptions())
    {
    }

    public TeammateStatusCache(
        IMemoryCache cache,
        ITeammateLookup lookup,
        IHostApplicationLifetime lifetime,
        ILogger<TeammateStatusCache> logger,
        TeammateStatusCacheOptions options)
    {
        _cache = cache;
        _lookup = lookup;
        _logger = logger;
        _options = options;
        _stopping = lifetime.ApplicationStopping;
        _gate = new SemaphoreSlim(Math.Max(1, options.MaxConcurrentLookups));
    }

    /// <summary>
    /// What is known about each of <paramref name="handles"/>, keyed by handle (case-insensitive). Waits up to
    /// <see cref="TeammateStatusCacheOptions.RequestBudget"/> for handles not asked about yet.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, TeammateCheck>> GetAsync(IEnumerable<string> handles, CancellationToken ct = default)
    {
        var distinct = handles
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Select(Normalize)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var missing = distinct.Where(h => !_cache.TryGetValue(CacheKey(h), out _)).ToList();
        if (missing.Count > 0)
        {
            var lookups = Task.WhenAll(missing.Select(StartLookup));
            try
            {
                await lookups.WaitAsync(_options.RequestBudget, ct);
            }
            catch (TimeoutException)
            {
                // The rest are reported as pending and keep going in the background.
            }
        }

        var result = new Dictionary<string, TeammateCheck>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in distinct)
        {
            result[handle] = _cache.TryGetValue(CacheKey(handle), out TeammateAnswer? answer) && answer != null
                ? answer.IsTeammate switch
                {
                    true => TeammateCheck.Teammate,
                    false => TeammateCheck.NotTeammate,
                    null => TeammateCheck.Failed,
                }
                : TeammateCheck.Pending;
        }

        return result;
    }

    private static string Normalize(string handle) => handle.Trim().ToLowerInvariant();

    private static string CacheKey(string handle) => CacheKeyPrefix + handle;

    private Task StartLookup(string handle)
    {
        var lookup = _inFlight.GetOrAdd(handle, h => new Lazy<Task>(() => Task.Run(() => LookUpAsync(h))));
        return lookup.Value;
    }

    // Never throws, so waiting for a batch never fails because of one handle.
    private async Task LookUpAsync(string handle)
    {
        try
        {
            await _gate.WaitAsync(_stopping);
            try
            {
                // Another request may have stored it while this one waited for its turn.
                if (_cache.TryGetValue(CacheKey(handle), out _))
                {
                    return;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stopping);
                timeout.CancelAfter(_options.LookupTimeout);
                try
                {
                    var isTeammate = await _lookup.IsTeammateAsync(handle, timeout.Token);
                    _cache.Set(CacheKey(handle), new TeammateAnswer(isTeammate), _options.AnswerLifetime);
                }
                catch (Exception ex) when (!_stopping.IsCancellationRequested)
                {
                    _logger.LogWarning(ex, "Could not check HQ status for {Handle} with the content platform", handle);
                    _cache.Set(CacheKey(handle), new TeammateAnswer(null), _options.FailureLifetime);
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "HQ status lookup for {Handle} failed unexpectedly", handle);
        }
        finally
        {
            _inFlight.TryRemove(handle, out _);
        }
    }

    /// <summary>A stored answer; <see cref="IsTeammate"/> is null when the platform couldn't be asked.</summary>
    private sealed record TeammateAnswer(bool? IsTeammate);
}

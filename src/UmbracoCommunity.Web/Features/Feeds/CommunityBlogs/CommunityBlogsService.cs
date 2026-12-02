using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UmbracoCommunity.BlogAnnouncements.Suppression;
using UmbracoCommunity.Web.Utilities;

namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

public sealed class CommunityBlogsService : ICommunityBlogsService
{
    private const string PrimaryCacheKey = "community-blogs:primary";
    private const string StaleCacheKey = "community-blogs:stale";
    private static readonly TimeSpan StaleFallbackDuration = TimeSpan.FromDays(30);

    private readonly CommunityBlogsAggregator _aggregator;
    private readonly CommunityBlogsImageDownloader _imageDownloader;
    private readonly IMemoryCache _cache;
    private readonly IOptionsMonitor<CommunityBlogsOptions> _options;
    private readonly ICommunityBlogsIndexer _indexer;
    private readonly ISuppressedBlogPosts _suppressed;
    private readonly ILogger<CommunityBlogsService> _logger;
    private readonly string _cacheFilePath;

    public CommunityBlogsService(
        CommunityBlogsAggregator aggregator,
        CommunityBlogsImageDownloader imageDownloader,
        IMemoryCache cache,
        IOptionsMonitor<CommunityBlogsOptions> options,
        IHostEnvironment hostEnvironment,
        ICommunityBlogsIndexer indexer,
        ISuppressedBlogPosts suppressed,
        ILogger<CommunityBlogsService> logger)
    {
        _aggregator = aggregator;
        _imageDownloader = imageDownloader;
        _cache = cache;
        _options = options;
        _indexer = indexer;
        _suppressed = suppressed;
        _logger = logger;

        var cacheDir = Path.Combine(hostEnvironment.ContentRootPath, "umbraco", "Data", "TEMP", "CommunityBlogsCache");
        Directory.CreateDirectory(cacheDir);
        _cacheFilePath = Path.Combine(cacheDir, "community-blogs.json");
    }

    // Serialises refresh cycles: the periodic timer never overlaps itself (awaited loop), but the
    // dashboard's manual "Poll now" can arrive mid-cycle — it then waits its turn instead of
    // running the fetch/detection/localization pipeline concurrently.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            await RefreshCoreAsync(cancellationToken);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var data = await _aggregator.BuildAsync(cancellationToken);
        if (data is null)
        {
            // The aggregator produced nothing (e.g. the upstream API is down), but the
            // block still serves posts from the disk/stale cache via GetData(). Rebuild the
            // search index from that fallback so search results don't diverge from what the
            // block renders. (Rebuild is idempotent and cheap — the set is capped at ~60.)
            // Suppressed posts stay in the index; search drops them at query time.
            var fallback = GetCachedData();
            if (fallback.Posts.Count > 0)
            {
                _indexer.Rebuild(fallback);
            }

            _logger.LogInformation("Community blogs refresh produced no data; keeping existing cache.");
            return;
        }

        data = await _imageDownloader.LocalizeAsync(data, cancellationToken);

        var primaryDuration = TimeSpan.FromMinutes(Math.Max(5, _options.CurrentValue.RefreshIntervalInMinutes));
        _cache.Set(PrimaryCacheKey, data, primaryDuration);
        _cache.Set(StaleCacheKey, data, new MemoryCacheEntryOptions { SlidingExpiration = StaleFallbackDuration });

        await WriteCacheFileAsync(data, cancellationToken);
        _indexer.Rebuild(data);
        _logger.LogInformation("Refreshed {Count} community blog posts.", data.Posts.Count);
    }

    public CommunityBlogsData GetData()
    {
        var data = GetCachedData();
        if (data.Posts.Count == 0)
        {
            return data;
        }

        // The caches (memory, disk, search index) keep every post, so unsuppressing a post shows it
        // again without a refetch; suppressed ones are only left out here, on the way out.
        var suppressed = _suppressed.GetSuppressedPostIds();
        if (suppressed.Count == 0)
        {
            return data;
        }

        var visible = data.Posts.Where(p => !IsSuppressed(p.Id, suppressed)).ToArray();
        return visible.Length == data.Posts.Count ? data : data with { Posts = visible };
    }

    public bool IsSuppressed(string? postId) => IsSuppressed(postId, _suppressed.GetSuppressedPostIds());

    private static bool IsSuppressed(string? postId, IReadOnlySet<Guid> suppressed)
        => suppressed.Count > 0 && Guid.TryParse(postId, out var id) && suppressed.Contains(id);

    /// <summary>Every cached post, suppressed ones included: memory, then disk, then stale, then empty.</summary>
    private CommunityBlogsData GetCachedData()
    {
        if (_cache.TryGetValue(PrimaryCacheKey, out CommunityBlogsData? primary) && primary is not null)
        {
            return primary;
        }

        // Disk is the durable cache. If a disk read fails or returns null (e.g. a corrupt
        // file, or a read racing a refresh write), we fall through to the stale in-memory
        // copy below as a backstop.
        var disk = TryReadCacheFile();
        if (disk is not null)
        {
            // Reseed the primary cache too, so subsequent requests in this window don't each
            // re-read the file synchronously until the next background refresh runs.
            var primaryDuration = TimeSpan.FromMinutes(Math.Max(5, _options.CurrentValue.RefreshIntervalInMinutes));
            _cache.Set(PrimaryCacheKey, disk, primaryDuration);
            _cache.Set(StaleCacheKey, disk, new MemoryCacheEntryOptions { SlidingExpiration = StaleFallbackDuration });
            return disk;
        }

        if (_cache.TryGetValue(StaleCacheKey, out CommunityBlogsData? stale) && stale is not null)
        {
            return stale;
        }

        return CommunityBlogsData.Empty;
    }

    public PagedCommunityBlogPosts GetPage(int page, int pageSize)
    {
        pageSize = Math.Max(1, pageSize);

        // Filtered before paging, so totals and page counts reflect what's actually shown.
        // GetData() has already left out suppressed posts.
        var posts = GetData().Posts
            .Where(p => !IsExcludedFromListings(p.Url))
            .ToArray();

        var totalItems = posts.Length;
        var totalPages = totalItems == 0 ? 0 : (int)Math.Ceiling(totalItems / (double)pageSize);
        var clampedPage = totalPages == 0 ? 1 : Math.Clamp(page, 1, totalPages);

        var items = posts
            .Skip((clampedPage - 1) * pageSize)
            .Take(pageSize)
            .ToArray();

        return new PagedCommunityBlogPosts(items, clampedPage, pageSize, totalItems, totalPages);
    }

    public bool IsExcludedFromListings(string? url)
        => ListingHostFilter.IsExcluded(url, _options.CurrentValue.ExcludedListingHosts);

    private async Task WriteCacheFileAsync(CommunityBlogsData data, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(data, CommunityBlogsJsonOptions.Default);
        await AtomicFile.WriteAllTextAsync(_cacheFilePath, json, _logger, cancellationToken);
    }

    private CommunityBlogsData? TryReadCacheFile()
    {
        try
        {
            if (!File.Exists(_cacheFilePath))
            {
                return null;
            }

            var json = File.ReadAllText(_cacheFilePath);
            return JsonSerializer.Deserialize<CommunityBlogsData>(json, CommunityBlogsJsonOptions.Default);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to read community blogs disk cache from {Path}.", _cacheFilePath);
            return null;
        }
    }
}

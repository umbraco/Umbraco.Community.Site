using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Cache;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Matching;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Fills the activity sections of a <see cref="CommunityProfile"/> (blog posts, videos, forum posts, packages,
/// social posts, meet-ups) from the external content platform, newest first. The platform profile is found by
/// the member's GitHub handle only. The result is cached per handle; if the platform has nothing, is not
/// configured or fails, the profile is returned unchanged. Platform activity from a source that was rejected for the
/// member (see <see cref="ProfileMatchStore"/>) is left out; that is checked on every call, outside the cache, so a
/// rejection takes effect at once. Activity the member added by hand and an admin verified
/// (see <see cref="ProfileActivityEntryService"/>) is added to the matching sections.
/// </summary>
public sealed class ProfileActivityService
{
    private const string CacheKeyPrefix = "ProfileActivity:";
    private const int MaxTextLength = 280;

    private readonly IProfileSyncClient _syncClient;
    private readonly ProfileActivityEntryService _activityEntryService;
    private readonly ProfileMatchStore _matchStore;
    private readonly IMvpDataService _mvpDataService;
    private readonly AppCaches _appCaches;
    private readonly IOptionsMonitor<ProfileActivityOptions> _options;
    private readonly ILogger<ProfileActivityService> _logger;
    private readonly IPackageVersionLookup? _packageVersions;
    private readonly ICrossPostJudge? _crossPostJudge;
    private readonly ProfileHistoryFillQueue? _historyQueue;

    public ProfileActivityService(
        IProfileSyncClient syncClient,
        ProfileActivityEntryService activityEntryService,
        ProfileMatchStore matchStore,
        IMvpDataService mvpDataService,
        AppCaches appCaches,
        IOptionsMonitor<ProfileActivityOptions> options,
        ILogger<ProfileActivityService> logger,
        IPackageVersionLookup? packageVersions = null,
        ICrossPostJudge? crossPostJudge = null,
        ProfileHistoryFillQueue? historyQueue = null)
    {
        _historyQueue = historyQueue;
        _packageVersions = packageVersions;
        _crossPostJudge = crossPostJudge;
        _syncClient = syncClient;
        _activityEntryService = activityEntryService;
        _matchStore = matchStore;
        _mvpDataService = mvpDataService;
        _appCaches = appCaches;
        _options = options;
        _logger = logger;
    }

    public async Task<CommunityProfile> EnrichAsync(CommunityProfile profile, CancellationToken cancellationToken = default)
    {
        var activity = await GetActivityAsync(profile.Handle, cancellationToken);
        var identity = ProfileMvp.Apply(profile.Identity, activity?.MvpYears, _mvpDataService.GetAll());
        var enriched = ReferenceEquals(identity, profile.Identity) ? profile : profile with { Identity = identity };

        if (activity != null)
        {
            enriched = enriched with
            {
                BlogPosts = activity.BlogPosts,
                Videos = activity.Videos,
                ForumPosts = activity.ForumPosts,
                ForumStats = activity.ForumStats,
                ActivityCounts = activity.ActivityCounts,
                Packages = activity.Packages,
                SocialPosts = activity.SocialPosts,
                SamePosts = activity.SamePosts,
                JudgingProgress = activity.JudgingProgress,
                Meetups = activity.Meetups,
                PullRequests = activity.PullRequests,
                Issues = activity.Issues,
                EventsAttended = activity.EventsAttended,
                EventTalks = activity.EventTalks,
                UProfiles = activity.UProfiles,
                PartialGroups = activity.PartialGroups,
                IsTeammate = activity.IsTeammate,
            };
            enriched = WithoutRejectedSources(enriched, await GetRejectedSourcesAsync(profile.Handle, cancellationToken));
        }

        return AddVerifiedActivity(enriched, await GetVerifiedActivityAsync(profile.Handle, cancellationToken), _activityEntryService.ImageUrl);
    }

    /// <summary>
    /// The MVP years the external content platform reports for <paramref name="handle"/>, from the same per-handle cache
    /// <see cref="EnrichAsync"/> uses. Null when the platform has no profile for the handle, is not configured or fails;
    /// pass the result to <see cref="ProfileMvp.Resolve"/>, which then falls back to the MVP list.
    /// </summary>
    public async Task<IReadOnlyList<int>?> GetPlatformMvpYearsAsync(string handle, CancellationToken cancellationToken = default) =>
        (await GetActivityAsync(handle, cancellationToken))?.MvpYears;

    private async Task<IReadOnlyList<ActivityEntryRecord>> GetVerifiedActivityAsync(string handle, CancellationToken cancellationToken)
    {
        try
        {
            return await _activityEntryService.GetVerifiedAsync(handle, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not load the activity {Handle} added by hand", handle);
            return [];
        }
    }

    private async Task<IReadOnlyList<string>> GetRejectedSourcesAsync(string handle, CancellationToken cancellationToken)
    {
        try
        {
            return await _matchStore.GetRejectedSourcesAsync(handle, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not load the rejected sources of {Handle}; showing all platform activity", handle);
            return [];
        }
    }

    /// <summary>
    /// Leaves out the items in the platform activity sections whose link comes from one of
    /// <paramref name="rejectedSources"/> (see <see cref="ProfileLinkMatchingService.SourceCovers"/>).
    /// </summary>
    internal static CommunityProfile WithoutRejectedSources(CommunityProfile profile, IReadOnlyList<string> rejectedSources)
    {
        if (rejectedSources.Count == 0)
        {
            return profile;
        }

        bool Keep(string? url) => url == null || !rejectedSources.Any(source => ProfileLinkMatchingService.SourceCovers(source, url));

        return profile with
        {
            BlogPosts = profile.BlogPosts.Where(p => Keep(p.Url)).ToList(),
            Videos = profile.Videos.Where(v => Keep(v.Url)).ToList(),
            ForumPosts = profile.ForumPosts.Where(p => Keep(p.Url)).ToList(),
            Packages = profile.Packages.Where(p => Keep(p.Url)).ToList(),
            SocialPosts = profile.SocialPosts.Where(p => Keep(p.Url)).ToList(),
            Meetups = profile.Meetups.Where(m => Keep(m.Url)).ToList(),
            PullRequests = profile.PullRequests.Where(p => Keep(p.Url)).ToList(),
            Issues = profile.Issues.Where(i => Keep(i.Url)).ToList(),
        };
    }

    /// <summary>
    /// Adds verified hand-added activity to the section its kind belongs to, newest first. A link the platform already
    /// reports for the member is not shown twice. The pictures members attached (their address from
    /// <paramref name="imageUrl"/>) go in <see cref="CommunityProfile.ActivityImages"/>, for the timeline cards.
    /// </summary>
    internal static CommunityProfile AddVerifiedActivity(
        CommunityProfile profile,
        IReadOnlyList<ActivityEntryRecord> entries,
        Func<ActivityEntryRecord, string?>? imageUrl = null)
    {
        if (entries.Count == 0)
        {
            return profile;
        }

        var images = new Dictionary<string, string>(profile.ActivityImages, StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (imageUrl?.Invoke(entry) is { Length: > 0 } url)
            {
                images[ProfileActivityEntry.ActivityId(entry.Id)] = url;
            }
        }

        DateTimeOffset At(ActivityEntryRecord entry) => new(entry.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        IEnumerable<ActivityEntryRecord> InSection(string group, IEnumerable<string> existingUrls) =>
            entries.Where(e => ProfileActivityEntry.Group(e.Kind) == group
                && !existingUrls.Contains(e.Url, StringComparer.OrdinalIgnoreCase));

        return profile with
        {
            BlogPosts = profile.BlogPosts
                .Concat(InSection(PlatformActivityGroups.Blog, profile.BlogPosts.Select(p => p.Url))
                    .Select(e => new ProfileBlogPost(e.Title, e.Url, At(e), null, e.Description, ProfileActivityEntry.ActivityId(e.Id))))
                .OrderByDescending(p => p.PublishedAt)
                .ToList(),
            Videos = profile.Videos
                .Concat(InSection(PlatformActivityGroups.Videos, profile.Videos.Select(v => v.Url))
                    .Select(e => new ProfileVideo(e.Title, e.Url, null, At(e), e.Description, ProfileActivityEntry.ActivityId(e.Id))))
                .OrderByDescending(v => v.PublishedAt)
                .ToList(),
            Packages = profile.Packages
                .Concat(InSection(PlatformActivityGroups.Packages, profile.Packages.Select(p => p.Url))
                    .Select(e => new ProfilePackage(e.Title, e.Url, [], e.Description, ProfileActivityEntry.ActivityId(e.Id), At(e))))
                .ToList(),
            Meetups = profile.Meetups
                .Concat(InSection(PlatformActivityGroups.Meetups, profile.Meetups.Select(m => m.Url ?? string.Empty))
                    .Select(e => new ProfileMeetup("Took part in", e.Title, null, At(e), e.Url, ProfileActivityEntry.ActivityId(e.Id))
                    {
                        Description = e.Description,
                    }))
                .OrderByDescending(m => m.Date)
                .ToList(),
            OtherActivities = profile.OtherActivities
                .Concat(InSection(PlatformActivityGroups.Other, [])
                    .Select(e => new ProfileOtherActivity(ProfileActivityEntry.KindLabel(e.Kind), e.Title, e.Url, At(e), e.Description, ProfileActivityEntry.ActivityId(e.Id))
                    {
                        IsTalk = e.Kind == ProfileActivityEntry.Talk,
                    }))
                .OrderByDescending(a => a.Date)
                .ToList(),
            ActivityImages = images,
        };
    }

    /// <summary>How long a fetched activity is kept: briefly while questions are left or the model is down, so the next visit carries on.</summary>
    private static TimeSpan ActivityTtl(ProfileActivity? activity, ProfileActivityOptions options) =>
        TimeSpan.FromMinutes(Math.Max(1, activity switch
        {
            { JudgingProgress: not null } => 5,
            { RetrySoon: true } => options.FailureCacheMinutes,
            _ => options.CacheMinutes,
        }));

    /// <summary>The runtime cache key of the activity fetched for the profile with this handle (cleared when an account is deleted).</summary>
    internal static string CacheKey(string handle) => CacheKeyPrefix + handle.ToLowerInvariant();

    private const string HistoryCacheKeyPrefix = "ProfileActivityHistory:";

    /// <summary>The runtime cache key of the older activity fetched for the profile with this handle (see <see cref="ProfileHistory"/>).</summary>
    internal static string HistoryCacheKey(string handle) => HistoryCacheKeyPrefix + handle.ToLowerInvariant();

    /// <summary>
    /// Forgets the activity fetched for the profile with this handle, its older activity included, so the next visit
    /// fetches it again (after an account is deleted, a link or activity is added, or the member's platform lookups resume).
    /// </summary>
    public static void ClearCaches(IAppPolicyCache cache, string handle)
    {
        cache.Clear(CacheKey(handle));
        cache.Clear(HistoryCacheKey(handle));
    }

    private async Task<ProfileActivity?> GetActivityAsync(string handle, CancellationToken cancellationToken)
    {
        var key = CacheKey(handle);
        if (_appCaches.RuntimeCache.Get(key) is CachedActivity cached)
        {
            if (cached.Activity is not { JudgingProgress: not null } pending)
            {
                return cached.Activity;
            }

            // Still building: every visit asks the next batch of questions, until none are left.
            var updated = await ApplyJudgmentAsync(pending, cancellationToken);
            _appCaches.RuntimeCache.Insert(key, () => new CachedActivity(updated), ActivityTtl(updated, _options.CurrentValue));
            return updated;
        }

        CachedActivity result;
        TimeSpan ttl;
        var options = _options.CurrentValue;
        try
        {
            result = new CachedActivity(await FetchAsync(handle, Math.Max(1, options.ItemsPerSection), cancellationToken));
            ttl = ActivityTtl(result.Activity, options);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not load activity for {Handle} from the content platform", handle);
            result = new CachedActivity(null);
            ttl = TimeSpan.FromMinutes(Math.Max(1, options.FailureCacheMinutes));
        }

        _appCaches.RuntimeCache.Insert(key, () => result, ttl);
        return result.Activity;
    }

    private async Task<ProfileActivity?> FetchAsync(string handle, int limit, CancellationToken cancellationToken)
    {
        var platformProfile = await _syncClient.FindProfileAsync(handle, cancellationToken);
        if (platformProfile == null)
        {
            return null;
        }

        // The exact forum counts come from their own endpoint. Losing them must not lose the rest of the profile's activity.
        var forumStatsTask = GetForumStatsAsync(platformProfile.Id, handle, cancellationToken);

        // Each section's newest items, to show; and, to count, everything in the last 12 months (see CountWindowAsync).
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var windowStart = today.AddMonths(-12).AddDays(1);

        // The GitHub counts too, over the same window (both dates included).
        var gitHubStatsTask = GetGitHubStatsAsync(platformProfile.Id, windowStart, today, handle, cancellationToken);

        string[] platformGroups = [.. PlatformActivityGroups.FromPlatform, LinkedInGroup, EventsGroup, TalksGroup];
        var fetched = await Task.WhenAll(platformGroups.Select(async group =>
        {
            try
            {
                var newest = await _syncClient.GetActivitiesAsync(platformProfile.Id, group, limit, cancellationToken);
                var window = await GetWindowAsync(platformProfile.Id, group, newest, limit, windowStart, handle, cancellationToken);
                return (Group: group, Newest: newest, Window: window);
            }
            catch (Exception ex) when (IsNewerGroup(group) && (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested))
            {
                // The GitHub, events and talks groups are newer than the rest: losing them must not lose the profile's other activity.
                _logger.LogWarning(ex, "Could not load the {Group} activity of {Handle} from the content platform", group, handle);
                return (Group: group, Newest: (IReadOnlyList<PlatformActivity>)[], Window: (IReadOnlyList<PlatformActivity>)[]);
            }
        }));

        // A group that gave as many items as asked for may have older ones than the profile holds: the timeline adds
        // those from the full history (see ProfileHistory).
        var partialGroups = fetched
            .Where(g => g.Group != LinkedInGroup && g.Newest.Count >= limit)
            .Select(g => g.Group)
            .ToHashSet(StringComparer.Ordinal);

        // LinkedIn posts are social posts: their text is the post (they have no title), and they join the social section.
        var groups = fetched.Where(g => g.Group != LinkedInGroup).ToArray();
        if (fetched.FirstOrDefault(g => g.Group == LinkedInGroup) is { Group: not null } linkedIn)
        {
            IReadOnlyList<PlatformActivity> AsSocial(IReadOnlyList<PlatformActivity> posts) =>
                posts.Select(a => string.IsNullOrWhiteSpace(a.Title) ? a with { Title = a.Summary, Platform = a.Platform ?? "linkedin" } : a).ToList();

            var socialIndex = Array.FindIndex(groups, g => g.Group == PlatformActivityGroups.Social);
            groups[socialIndex] = (
                PlatformActivityGroups.Social,
                groups[socialIndex].Newest.Concat(AsSocial(linkedIn.Newest)).ToList(),
                groups[socialIndex].Window.Concat(AsSocial(linkedIn.Window)).ToList());
        }

        IReadOnlyList<PlatformActivity> Newest(string group) => Usable(group, groups.First(g => g.Group == group).Newest, limit);
        IReadOnlyList<PlatformActivity> Window(string group) => Usable(group, groups.First(g => g.Group == group).Window, int.MaxValue);

        // What the profile holds: everything from the last 12 months, plus the newest few of a quiet section, which may
        // be older (so a profile with little recent activity still has something to show).
        IReadOnlyList<PlatformActivity> Held(string group) =>
            Newest(group).Concat(Window(group)).DistinctBy(a => a.Id).OrderByDescending(a => a.OccurredAt).ToList();

        var forumStats = await forumStatsTask;
        var gitHubStats = await gitHubStatsTask;
        var releaseKinds = await FindReleaseKindsAsync(Held(PlatformActivityGroups.Packages), cancellationToken);

        var shown = BuildActivity(platformProfile, Held, releaseKinds);
        var counted = BuildActivity(platformProfile, Window, releaseKinds);
        var activityCounts = new Dictionary<string, int>
        {
            [PlatformActivityGroups.Blog] = counted.BlogPosts.Count,
            [PlatformActivityGroups.Videos] = counted.Videos.Count,
            // Every release counts, not just each package once: updates released is the figure of interest.
            [PlatformActivityGroups.Packages] = counted.Packages.Count,
            // Topics and accepted answers are both listed in the forum section; the forum counts cover calendar months,
            // which would drop answers from the first weeks of the rolling window.
            [PlatformActivityGroups.Forum] = counted.ForumPosts.Count(p => !p.IsSolution),
            [ProfileActivityGraph.SolvedKey] = counted.ForumPosts.Count(p => p.IsSolution),
            // Events attended and talks at Umbraco's events are events, so they count with the meet-ups.
            [PlatformActivityGroups.Meetups] = counted.Meetups.Count + counted.EventsAttended.Count + counted.EventTalks.Count,
            // The platform's exact GitHub counts when it has them (no cap), else what was listed in the window.
            [PlatformActivityGroups.PullRequests] = gitHubStats?.PullRequestsMerged ?? counted.PullRequests.Count,
            [PlatformActivityGroups.Issues] = gitHubStats?.IssuesOpened ?? counted.Issues.Count,
        };
        if (gitHubStats != null)
        {
            // Issue comments and reviews are only ever counted, never listed.
            activityCounts[ProfileActivityGraph.IssueCommentsKey] = gitHubStats.IssueComments;
            activityCounts[ProfileActivityGraph.ReviewsKey] = gitHubStats.Reviews;
        }

        var activity = shown with
        {
            ForumStats = forumStats,
            ActivityCounts = activityCounts,
            SocialToJudge = shown.SocialPosts.Concat(counted.SocialPosts).DistinctBy(p => p.ActivityId ?? p.Url).ToList(),
            CountedSocialPosts = counted.SocialPosts,
            PartialGroups = partialGroups,
        };
        return await ApplyJudgmentAsync(activity, cancellationToken);
    }

    /// <summary>
    /// The profile's full activity (see <see cref="ProfileHistory"/>): <paramref name="profile"/> as <see cref="EnrichAsync"/>
    /// returns it, choices not applied, with its older activity added when that is cached. Never fetches it here: when it
    /// isn't cached, or is stale, a fill is queued (unless <paramref name="mayFill"/> is false, e.g. for a bot) and the
    /// profile is returned with what it has (a stale copy is still used). Rejected sources are left out on every call.
    /// </summary>
    public async Task<ProfileFullActivity> GetFullActivityAsync(CommunityProfile profile, bool mayFill = true, CancellationToken cancellationToken = default)
    {
        var groups = ProfileHistory.GroupsToFill(profile);
        if (groups.Count == 0)
        {
            return new ProfileFullActivity(profile, false);
        }

        var snapshot = _appCaches.RuntimeCache.Get(HistoryCacheKey(profile.Handle)) as ProfileHistorySnapshot;
        var needsFill = snapshot == null || snapshot.FreshUntil <= DateTimeOffset.UtcNow || !groups.IsSubsetOf(snapshot.Groups);
        if (needsFill && mayFill && _historyQueue != null)
        {
            _ = _historyQueue.Enqueue(profile.Handle, groups);
        }

        if (snapshot == null)
        {
            return new ProfileFullActivity(profile, _historyQueue?.IsPending(profile.Handle) == true);
        }

        var merged = WithoutRejectedSources(ProfileHistory.Merge(profile, snapshot), await GetRejectedSourcesAsync(profile.Handle, cancellationToken));
        return new ProfileFullActivity(merged, false);
    }

    /// <summary>
    /// <see cref="GetFullActivityAsync"/>, but when the older activity isn't cached yet, waits up to <paramref name="wait"/>
    /// for the queued fill (the member's own account page; the fill still goes through the queue and its limits).
    /// </summary>
    public async Task<ProfileFullActivity> WaitForFullActivityAsync(CommunityProfile profile, TimeSpan wait, CancellationToken cancellationToken = default)
    {
        var full = await GetFullActivityAsync(profile, cancellationToken: cancellationToken);
        if (!full.IsFilling || _historyQueue == null)
        {
            return full;
        }

        var fill = _historyQueue.Enqueue(profile.Handle, ProfileHistory.GroupsToFill(profile));
        await Task.WhenAny(fill, Task.Delay(wait, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return await GetFullActivityAsync(profile, mayFill: false, cancellationToken);
    }

    /// <summary>
    /// Fetches the activity of <paramref name="handle"/> in <paramref name="groups"/> that is older than the profile's
    /// 12-month window (overlapping it by <see cref="ProfileHistory.WindowOverlapDays"/>), following the platform's cursor
    /// to the end, <see cref="ProfileHistory.PageLimit"/> items a request with <see cref="ProfileHistory.DelayBetweenRequests"/>
    /// between them, and caches it (see <see cref="ProfileHistory"/>). Called by <see cref="ProfileHistoryFillService"/>
    /// only. A fill that fails or runs out of time part-way keeps what it fetched, briefly; a stale copy that held more is
    /// kept instead.
    /// </summary>
    public async Task FillHistoryAsync(string handle, IReadOnlySet<string> groups, CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ProfileHistory.FillTimeout);
        var token = timeout.Token;

        var to = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-12).AddDays(1 + ProfileHistory.WindowOverlapDays);
        var fetched = groups.ToDictionary(g => g, _ => new List<PlatformActivity>(), StringComparer.Ordinal);
        var requests = 0;
        var complete = true;
        PlatformProfile? platformProfile = null;
        try
        {
            platformProfile = await _syncClient.FindProfileAsync(handle, token);
            foreach (var group in platformProfile != null ? ProfileHistory.FillableGroups.Where(groups.Contains) : [])
            {
                string? cursor = null;
                while (true)
                {
                    if (requests > 0)
                    {
                        await Task.Delay(ProfileHistory.DelayBetweenRequests, token);
                    }

                    var page = await _syncClient.GetActivitiesPageAsync(platformProfile!.Id, group, to, ProfileHistory.PageLimit, cursor, token);
                    requests++;
                    fetched[group].AddRange(page.Items);

                    // A cursor that doesn't move on would never end.
                    if (!page.HasMore || page.Items.Count == 0 || string.IsNullOrEmpty(page.NextCursor) || page.NextCursor == cursor)
                    {
                        break;
                    }

                    cursor = page.NextCursor;
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not fetch all older activity of {Handle} from the content platform; using what was fetched", handle);
            complete = false;
        }

        IReadOnlyList<PlatformActivity> Items(string group) =>
            fetched.TryGetValue(group, out var items) ? Usable(group, items.DistinctBy(a => a.Id).ToList(), int.MaxValue) : [];

        var releaseKinds = groups.Contains(PlatformActivityGroups.Packages)
            ? await FindReleaseKindsAsync(Items(PlatformActivityGroups.Packages), cancellationToken)
            : new ReleaseKinds([], []);
        var built = BuildActivity(platformProfile ?? new PlatformProfile(string.Empty, []), Items, releaseKinds);
        var freshFor = complete ? ProfileHistory.FreshFor : TimeSpan.FromMinutes(Math.Max(1, _options.CurrentValue.FailureCacheMinutes));
        var snapshot = new ProfileHistorySnapshot(groups, DateTimeOffset.UtcNow + freshFor, complete)
        {
            BlogPosts = built.BlogPosts,
            Videos = built.Videos,
            ForumPosts = built.ForumPosts,
            Packages = built.Packages,
            Meetups = built.Meetups,
            EventsAttended = built.EventsAttended,
            EventTalks = built.EventTalks,
            PullRequests = built.PullRequests,
            Issues = built.Issues,
        };

        var key = HistoryCacheKey(handle);
        if (!complete && _appCaches.RuntimeCache.Get(key) is ProfileHistorySnapshot previous && previous.Count > snapshot.Count && groups.IsSubsetOf(previous.Groups))
        {
            // The stale copy has more than this cut-off fill: keep using it, and try again soon.
            snapshot = previous with { FreshUntil = snapshot.FreshUntil };
        }

        _appCaches.RuntimeCache.Insert(key, () => snapshot, ProfileHistory.KeptFor);
        _logger.LogInformation(
            "Fetched a member's older activity: {Requests} requests, {Items} items, {Groups} groups in {Milliseconds} ms (complete: {Complete})",
            requests, snapshot.Count, groups.Count, started.ElapsedMilliseconds, complete);
    }

    /// <summary>
    /// Asks the model about the social post pairs still waiting (a batch at a time; answers already kept cost nothing),
    /// and updates what depends on the answers: the merged pairs, the social count, and the progress while pairs are left.
    /// </summary>
    private async Task<ProfileActivity> ApplyJudgmentAsync(ProfileActivity activity, CancellationToken cancellationToken)
    {
        var judgment = await FindSamePostsAsync(activity.SocialToJudge, cancellationToken);
        var counts = new Dictionary<string, int>(activity.ActivityCounts ?? new Dictionary<string, int>())
        {
            // A post shared more than once counts once, as on the timeline.
            [PlatformActivityGroups.Social] = ProfileTimeline.MergeCrossPosts(activity.CountedSocialPosts.Select(p => new ProfileTimelineEntry(
                PlatformActivityGroups.Social, p.ActivityId, p.Text, p.Url, null, p.PostedAt, p.Platform, null)), judgment.Same).Count,
        };

        return activity with
        {
            SamePosts = judgment.Same,
            ActivityCounts = counts,
            JudgingProgress = judgment.HasMoreToAsk ? new ProfileJudgingProgress(judgment.Answered, judgment.Total) : null,
            RetrySoon = judgment.ModelUnavailable,
        };
    }

    /// <summary>
    /// The pairs of social posts a model says are the same post shared twice. Empty when the check is off,
    /// there is no judge or model, or no posts could match; never throws, so a model problem can't lose the profile.
    /// </summary>
    private async Task<CrossPostJudgment> FindSamePostsAsync(IReadOnlyList<ProfileSocialPost> posts, CancellationToken cancellationToken)
    {
        if (_crossPostJudge is null || !_options.CurrentValue.AiCrossPostCheck)
        {
            return CrossPostJudgment.None;
        }

        try
        {
            var pairs = ProfileTimeline.CandidatePairs(posts.Select(p => new ProfileTimelineEntry(
                PlatformActivityGroups.Social, p.ActivityId, p.Text, p.Url, null, p.PostedAt, p.Platform, null)));
            return await _crossPostJudge.JudgeAsync(pairs, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not check for cross-posted social posts");
            return new CrossPostJudgment(new HashSet<string>(), 0, 0, ModelUnavailable: true);
        }
    }

    /// <summary>
    /// The platform's group for LinkedIn posts. It only returns them when asked for by name, and they are shown with
    /// the other social posts, so the group is not a section of its own in <see cref="PlatformActivityGroups.FromPlatform"/>.
    /// A person can have more than one LinkedIn identity, so some profiles may show fewer posts than expected.
    /// </summary>
    private const string LinkedInGroup = "linkedin";

    /// <summary>
    /// The platform's group for the events Umbraco organises that the member attended (Codegarden, Umbraco DK Festival and
    /// the other events it imports), in person or online: one item per event, without a link, Codegarden's with the
    /// platform <see cref="CodegardenPlatform"/>. They are shown in the Events section
    /// (<see cref="PlatformActivityGroups.Meetups"/>) with the meet-ups, so the group is not a section of its own in
    /// <see cref="PlatformActivityGroups.FromPlatform"/>. It holds everything the platform's older <c>codegarden</c> group
    /// does, so that one is never asked for as well (Codegarden would show twice).
    /// </summary>
    internal const string EventsGroup = "events";

    /// <summary>The platform an attended Codegarden comes with; every other event attended has <c>event</c>.</summary>
    internal const string CodegardenPlatform = "codegarden";

    /// <summary>
    /// The platform's group for the talks the member gave at events Umbraco organises, imported from Sessionize: the
    /// session title, "Spoke at {event}" as the summary, dated on the event day, without a link. They are events too,
    /// shown in the Events section (<see cref="PlatformActivityGroups.Meetups"/>) beside the meet-up talks, so the group is
    /// not a section of its own in <see cref="PlatformActivityGroups.FromPlatform"/>.
    /// </summary>
    internal const string TalksGroup = "talks";

    /// <summary>The groups whose items have no page to link to: events attended and talks at Umbraco's events.</summary>
    private static bool HasNoPages(string group) => group is EventsGroup or TalksGroup;

    /// <summary>The most items counted per section; a member with more is counted as having this many.</summary>
    private const int MaxCountedPerSection = 500;

    /// <summary>
    /// Everything in a section since <paramref name="windowStart"/>. The newest items already fetched are the whole
    /// answer unless they might have been cut off (as many as asked for, the oldest still inside the window); then the
    /// rest is fetched. Failing to count must not lose the items: it falls back to what was fetched.
    /// </summary>
    private async Task<IReadOnlyList<PlatformActivity>> GetWindowAsync(
        string platformProfileId,
        string group,
        IReadOnlyList<PlatformActivity> newest,
        int limit,
        DateOnly windowStart,
        string handle,
        CancellationToken cancellationToken)
    {
        bool InWindow(PlatformActivity a) => DateOnly.FromDateTime(a.OccurredAt.UtcDateTime) >= windowStart;
        var inWindow = newest.Where(InWindow).ToList();
        if (newest.Count < limit || inWindow.Count < newest.Count)
        {
            return inWindow;
        }

        try
        {
            return await _syncClient.GetActivitiesSinceAsync(platformProfileId, group, windowStart, MaxCountedPerSection, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not count the {Group} activity of {Handle} from the content platform", group, handle);
            return inWindow;
        }
    }

    /// <summary>
    /// The items that can be shown: with a title, and a web address to link to. Events attended and talks have no
    /// address, so for them none is needed (but one they do have must still be a web address).
    /// </summary>
    private static IReadOnlyList<PlatformActivity> Usable(string group, IReadOnlyList<PlatformActivity> items, int limit) =>
        items
            .Where(a => !string.IsNullOrWhiteSpace(a.Title)
                && (IsWebUrl(a.Url) || (HasNoPages(group) && a.Url == null)))
            .OrderByDescending(a => a.OccurredAt)
            .Take(limit)
            .ToList();

    private static ProfileActivity BuildActivity(
        PlatformProfile platformProfile, Func<string, IReadOnlyList<PlatformActivity>> items, ReleaseKinds releaseKinds) =>
        new(
            MvpYears: platformProfile.MvpYears,
            BlogPosts: items(PlatformActivityGroups.Blog)
                .Select(a => new ProfileBlogPost(a.Title!, a.Url!, a.OccurredAt, a.Platform, Truncate(a.Summary), a.Id))
                .ToList(),
            Videos: items(PlatformActivityGroups.Videos)
                .Select(a => new ProfileVideo(a.Title!, a.Url!, a.ImageUrl, a.OccurredAt, Truncate(a.Summary), a.Id))
                .ToList(),
            ForumPosts: items(PlatformActivityGroups.Forum)
                .Select(a => new ProfileForumPost(a.Title!, a.Url!, a.OccurredAt, null, a.Id, IsSolution(a.Type)))
                .ToList(),
            Packages: items(PlatformActivityGroups.Packages)
                .DistinctBy(a => a.Url)
                .Select(a => new ProfilePackage(
                    a.Title!, a.Url!, [], Truncate(a.Summary), a.Id, a.OccurredAt,
                    IsNew: releaseKinds.First.Contains(a.Id),
                    IsMajor: releaseKinds.Major.Contains(a.Id)))
                .ToList(),
            SocialPosts: items(PlatformActivityGroups.Social)
                .Select(a => new ProfileSocialPost(a.Platform ?? "Social", a.Url!, Truncate(a.Title)!, a.OccurredAt, a.Id))
                .ToList(),
            // An RSVP, an attendance, hosting and speaking at the same event are one item, shown as the most
            // notable of them (speaking, then hosting, then signing up), which still knows every role the member had
            // there (so hosting an event they also spoke at counts as hosting). Items without a link can't be matched.
            Meetups: items(PlatformActivityGroups.Meetups)
                .GroupBy(a => a.Url)
                .SelectMany(g => g.Key == null
                    ? g.Select(a => (Shown: a, Roles: (IReadOnlyList<PlatformActivity>)[a]))
                    : [(g.OrderByDescending(a => MeetupRank(a.Type)).ThenByDescending(a => a.OccurredAt).First(), g.ToList())])
                .OrderByDescending(m => m.Shown.OccurredAt)
                .Select(m => new ProfileMeetup(MeetupAction(m.Shown.Type), m.Shown.Title!, null, m.Shown.OccurredAt, m.Shown.Url, m.Shown.Id)
                {
                    Spoke = m.Roles.Any(a => MeetupRank(a.Type) == MeetupSpoke),
                    Hosted = m.Roles.Any(a => MeetupRank(a.Type) == MeetupHosted),
                })
                .ToList())
        {
            PullRequests = GitHubItems(items(PlatformActivityGroups.PullRequests)),
            Issues = GitHubItems(items(PlatformActivityGroups.Issues)),
            EventsAttended = EventAttendanceItems(items(EventsGroup)),
            EventTalks = EventTalkItems(items(TalksGroup)),
            UProfiles = UProfileItems(platformProfile.UProfiles),
            IsTeammate = platformProfile.IsTeammate,
        };

    /// <summary>
    /// The uProfiles featuring the member, newest first, each once. They come with the profile itself (all of them, not
    /// a window of activity), so the timeline's full history needs nothing more for them.
    /// </summary>
    internal static IReadOnlyList<ProfileUProfile> UProfileItems(IReadOnlyList<PlatformUProfile> items) =>
        items
            .Where(u => !string.IsNullOrWhiteSpace(u.Title) && IsWebUrl(u.Url))
            .Select(u => new ProfileUProfile(u.Title.Trim(), u.Url.Trim(), u.PublishedAt, ProfileUProfile.ActivityIdFor(u.Url)))
            .DistinctBy(u => u.ActivityId, StringComparer.Ordinal)
            .OrderByDescending(u => u.Date)
            .ToList();

    /// <summary>The groups added to the platform after the others, whose failing must not lose the rest of the activity.</summary>
    private static bool IsNewerGroup(string group) =>
        group is PlatformActivityGroups.PullRequests or PlatformActivityGroups.Issues or EventsGroup or TalksGroup;

    /// <summary>
    /// The events attended, newest first. The platform sends at most one per event; should it send two (in person and
    /// online), the one in person is kept.
    /// </summary>
    private static IReadOnlyList<ProfileEventAttendance> EventAttendanceItems(IReadOnlyList<PlatformActivity> items) =>
        items
            .GroupBy(a => a.Title!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(a => HowAttended(a) == InPerson).ThenByDescending(a => a.OccurredAt).First())
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new ProfileEventAttendance(a.Title!.Trim(), HowAttended(a), a.OccurredAt, a.Id)
            {
                IsCodegarden = string.Equals(a.Platform, CodegardenPlatform, StringComparison.OrdinalIgnoreCase),
            })
            .ToList();

    private const string InPerson = "In person";

    /// <summary>The talks given at Umbraco's events, newest first, once each.</summary>
    private static IReadOnlyList<ProfileEventTalk> EventTalkItems(IReadOnlyList<PlatformActivity> items) =>
        items
            .DistinctBy(a => a.Id)
            .OrderByDescending(a => a.OccurredAt)
            .Select(a => new ProfileEventTalk(
                a.Title!.Trim(), string.IsNullOrWhiteSpace(a.Summary) ? null : a.Summary.Trim(), a.OccurredAt, a.Id))
            .ToList();

    /// <summary>
    /// How the member took part in an event: from the type (<c>event:attended:in_person</c> or
    /// <c>event:attended:online</c>), else the platform's own summary.
    /// </summary>
    internal static string? HowAttended(PlatformActivity activity) =>
        activity.Type.EndsWith(":in_person", StringComparison.OrdinalIgnoreCase) ? InPerson
        : activity.Type.EndsWith(":online", StringComparison.OrdinalIgnoreCase) ? "Online"
        : string.IsNullOrWhiteSpace(activity.Summary) ? null
        : activity.Summary.Trim();

    private static IReadOnlyList<ProfileGitHubItem> GitHubItems(IReadOnlyList<PlatformActivity> items) =>
        items
            .DistinctBy(a => a.Url)
            .Select(a => new ProfileGitHubItem(a.Title!, a.Url!, GitHubRepository(a.Url), a.OccurredAt, a.Id))
            .ToList();

    /// <summary>
    /// The repository a GitHub pull request or issue address belongs to, as <c>owner/name</c>
    /// (<c>https://github.com/umbraco/Umbraco-CMS/pull/123</c> → <c>umbraco/Umbraco-CMS</c>); null for any other address.
    /// </summary>
    internal static string? GitHubRepository(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 ? $"{segments[0]}/{segments[1]}" : null;
    }

    /// <summary>The most packages asked NuGet about for one profile (the newest releases first), and how many at once.</summary>
    private const int MaxPackagesLookedUp = 40;

    private const int MaxConcurrentLookups = 4;

    /// <summary>
    /// The ids of the release activities that are a package's very first release (the version released is the first
    /// version NuGet lists for the package) and of those that are a major release (see
    /// <see cref="PackageReleases.IsMajorRelease"/>, against the versions NuGet lists). The content platform sends only
    /// the version of each release, not the one before it, so NuGet's list is what tells them apart. A package NuGet
    /// can't be asked about, or that can't be reached, is treated as a routine release.
    /// </summary>
    private async Task<ReleaseKinds> FindReleaseKindsAsync(IReadOnlyList<PlatformActivity> releases, CancellationToken cancellationToken)
    {
        var kinds = new ReleaseKinds(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        if (_packageVersions == null)
        {
            return kinds;
        }

        var byPackage = releases
            .Where(r => PackageReleases.IdOf(r.Url) != null && PackageReleases.VersionOf(r.Url) != null)
            .GroupBy(r => PackageReleases.IdOf(r.Url)!)
            .Take(MaxPackagesLookedUp)
            .ToList();
        using var gate = new SemaphoreSlim(MaxConcurrentLookups);
        var versionLists = await Task.WhenAll(byPackage.Select(async g =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                return (Releases: g, Versions: await _packageVersions.GetVersionsAsync(g.Key, cancellationToken));
            }
            finally
            {
                gate.Release();
            }
        }));

        foreach (var (group, versions) in versionLists)
        {
            if (versions is not { Count: > 0 })
            {
                continue;
            }

            foreach (var release in group)
            {
                var version = PackageReleases.VersionOf(release.Url);
                if (PackageReleases.SameVersion(version, versions[0]))
                {
                    kinds.First.Add(release.Id);
                }
                else if (PackageReleases.IsMajorRelease(version, versions))
                {
                    kinds.Major.Add(release.Id);
                }
            }
        }

        return kinds;
    }

    /// <summary>The ids of the releases that are a package's first, and of those that are a major release.</summary>
    private sealed record ReleaseKinds(HashSet<string> First, HashSet<string> Major);

    /// <summary>The months the forum counts cover; matches the 12-month activity graph.</summary>
    private const int ForumStatsMonths = 12;

    private async Task<PlatformForumStats?> GetForumStatsAsync(string platformProfileId, string handle, CancellationToken cancellationToken)
    {
        try
        {
            return await _syncClient.GetForumStatsAsync(platformProfileId, ForumStatsMonths, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not load the forum counts of {Handle} from the content platform", handle);
            return null;
        }
    }

    private async Task<PlatformGitHubStats?> GetGitHubStatsAsync(
        string platformProfileId, DateOnly from, DateOnly to, string handle, CancellationToken cancellationToken)
    {
        try
        {
            return await _syncClient.GetGitHubStatsAsync(platformProfileId, from, to, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not load the GitHub counts of {Handle} from the content platform", handle);
            return null;
        }
    }

    /// <summary>An accepted answer (<c>discourse:solution:accepted</c>) rather than a topic the member started.</summary>
    private static bool IsSolution(string type) => type.Contains("solution", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What the member did at a meet-up: speaking and hosting are their own, and everything else (an RSVP or a
    /// confirmed attendance) reads as signed up, since attendance can't be verified.
    /// </summary>
    internal static string MeetupAction(string type) => MeetupRank(type) switch
    {
        MeetupSpoke => "Spoke at",
        MeetupHosted => "Hosted",
        _ => "Signed up",
    };

    private const int MeetupSpoke = 2;
    private const int MeetupHosted = 1;

    /// <summary>How notable a meet-up activity is: speaking above hosting above signing up (0).</summary>
    private static int MeetupRank(string type) =>
        type.Contains("spoke", StringComparison.OrdinalIgnoreCase) ? MeetupSpoke
        : type.Contains("hosted", StringComparison.OrdinalIgnoreCase) ? MeetupHosted
        : 0;

    // Platform text is shown as a link target, so only plain web addresses are accepted.
    private static bool IsWebUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    private static string? Truncate(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= MaxTextLength ? trimmed : trimmed[..MaxTextLength].TrimEnd() + "…";
    }

    private sealed record ProfileActivity(
        IReadOnlyList<int> MvpYears,
        IReadOnlyList<ProfileBlogPost> BlogPosts,
        IReadOnlyList<ProfileVideo> Videos,
        IReadOnlyList<ProfileForumPost> ForumPosts,
        IReadOnlyList<ProfilePackage> Packages,
        IReadOnlyList<ProfileSocialPost> SocialPosts,
        IReadOnlyList<ProfileMeetup> Meetups)
    {
        public PlatformForumStats? ForumStats { get; init; }

        public IReadOnlyList<ProfileGitHubItem> PullRequests { get; init; } = [];

        public IReadOnlyList<ProfileGitHubItem> Issues { get; init; } = [];

        public IReadOnlyList<ProfileEventAttendance> EventsAttended { get; init; } = [];

        public IReadOnlyList<ProfileEventTalk> EventTalks { get; init; } = [];

        public IReadOnlyList<ProfileUProfile> UProfiles { get; init; } = [];

        /// <summary>See <see cref="CommunityProfile.IsTeammate"/>.</summary>
        public bool IsTeammate { get; init; }

        /// <summary>See <see cref="CommunityProfile.PartialGroups"/>.</summary>
        public IReadOnlySet<string> PartialGroups { get; init; } = new HashSet<string>();

        public IReadOnlyDictionary<string, int>? ActivityCounts { get; init; }

        public IReadOnlySet<string> SamePosts { get; init; } = new HashSet<string>();

        /// <summary>The social posts the model is asked about (those shown and those counted).</summary>
        public IReadOnlyList<ProfileSocialPost> SocialToJudge { get; init; } = [];

        /// <summary>The social posts in the 12-month window, for the social count.</summary>
        public IReadOnlyList<ProfileSocialPost> CountedSocialPosts { get; init; } = [];

        /// <summary>Set while some pairs of social posts still wait for the model's answer; null once there are none left.</summary>
        public ProfileJudgingProgress? JudgingProgress { get; init; }

        /// <summary>True when the model could not be reached, so the result is kept only briefly and tried again.</summary>
        public bool RetrySoon { get; init; }
    }

    // Wraps the (possibly null) answer so "nothing found" is cached too.
    private sealed record CachedActivity(ProfileActivity? Activity);
}

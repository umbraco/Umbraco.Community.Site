using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Infrastructure.BackgroundJobs;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// Fills the community activity feed. Every <see cref="RunPeriod"/> it goes through the finished, shown profiles, reads
/// each one's activity as their profile timeline does (<see cref="ProfileActivityService"/>, which caches it per member)
/// and stores the items <see cref="ProfileFeed.IsStored"/> lets in, marking those <see cref="ProfileFeed.IsIncluded"/> puts in
/// the feed (<see cref="ProfileFeedStore.SyncMemberAsync"/>; the rest only order the profile directory).
/// Items no longer in a member's activity are deleted, but only when it could be loaded: with the external content
/// platform down, nothing is deleted. It also records whether the member works at Umbraco HQ: in the
/// <see cref="HqMemberGroup"/> member group or marked as a teammate by the platform
/// (<see cref="MemberProfileStore.SetTeammateAsync"/>; the feed leaves them out) and fetches previews for the newest
/// feed items (<see cref="CommunityActivityPictureService.WarmUpDays"/>) through <see cref="ProfileTimelinePreviewService"/>,
/// so their cards have pictures. Only the scheduling publisher (or a single server) runs it. Nothing here decides
/// what may be shown; <see cref="ProfileFeedService"/> checks that when the feed is read.
/// </summary>
public sealed class ProfileFeedJob(
    IRuntimeState runtimeState,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IMemoryCache cache,
    ILogger<ProfileFeedJob> logger) : RecurringBackgroundJobBase(RunPeriod)
{
    /// <summary>How often the feed is filled, and so about how long new activity takes to show in it.</summary>
    public static readonly TimeSpan RunPeriod = TimeSpan.FromMinutes(30);

    private static readonly ServerRole[] AllowedServerRoles = [ServerRole.Single, ServerRole.SchedulingPublisher];

    /// <summary>
    /// The pause between profiles, so a run with nothing cached (after a restart or deploy) stays under the content
    /// platform's rate limit: a profile that hits it isn't loaded that run, so for example an HQ teammate would stay on the
    /// wall until the next one. 146 profiles take about two and a half minutes, well inside <see cref="RunPeriod"/>.
    /// </summary>
    public static readonly TimeSpan ProfileSpacing = TimeSpan.FromSeconds(1);

    /// <summary>A few minutes after start-up, so it doesn't compete with a cold start.</summary>
    public override TimeSpan Delay => TimeSpan.FromMinutes(3);

    public override ServerRole[] ServerRoles => AllowedServerRoles;

    public override async Task RunJobAsync(CancellationToken cancellationToken)
    {
        if (runtimeState.Level != RuntimeLevel.Run)
        {
            return;
        }

        try
        {
            IReadOnlyList<VisibleProfile> profiles;
            bool hqGroupExists;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                profiles = await scope.ServiceProvider.GetRequiredService<MemberProfileStore>().ListVisibleAsync(ct: cancellationToken);
                hqGroupExists = await HqMemberGroup.ExistsAsync(scope.ServiceProvider.GetRequiredService<IMemberGroupService>());
            }

            int added = 0, failed = 0;
            for (var i = 0; i < profiles.Count; i++)
            {
                var profile = profiles[i];
                cancellationToken.ThrowIfCancellationRequested();
                if (i > 0)
                {
                    await Task.Delay(ProfileSpacing, timeProvider, cancellationToken);
                }

                try
                {
                    // A scope per member keeps what each one loads from piling up over a long run.
                    await using var scope = scopeFactory.CreateAsyncScope();
                    added += await SyncAsync(scope.ServiceProvider, profile, hqGroupExists, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    failed++;
                    logger.LogWarning(ex, "Could not update the activity feed items of {Handle}", profile.Handle);
                }
            }

            // The directory's order on this server follows straight away; other servers' copies expire on their own.
            ProfileRecencyService.ClearCache(cache);

            logger.LogInformation(
                "Updated the community activity feed from {Count} profiles: {Added} new items, {Failed} profiles failed.",
                profiles.Count, added, failed);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down; the next run starts again.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Updating the community activity feed failed.");
        }
    }

    private Task<int> SyncAsync(IServiceProvider services, VisibleProfile profile, bool hqGroupExists, CancellationToken cancellationToken)
    {
        var externalMembers = services.GetRequiredService<IExternalMemberService>();
        return SyncProfileAsync(
            services.GetRequiredService<ProfileActivityService>(),
            services.GetRequiredService<ProfileFeedStore>(),
            profile,
            timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken,
            services.GetRequiredService<MemberProfileStore>(),
            services.GetRequiredService<ProfileTimelinePreviewService>(),
            logger,
            hqGroupExists ? key => HqMemberGroup.IsMemberAsync(externalMembers, key) : null);
    }

    /// <summary>Stores one member's feed items from their activity as their profile shows it. Returns how many were new.</summary>
    internal static async Task<int> SyncProfileAsync(
        ProfileActivityService activityService,
        ProfileFeedStore feedStore,
        VisibleProfile profile,
        DateTime nowUtc,
        CancellationToken cancellationToken = default,
        MemberProfileStore? profileStore = null,
        ProfileTimelinePreviewService? previews = null,
        ILogger? logger = null,
        Func<Guid, Task<bool>>? isInHqGroup = null)
    {
        var enriched = await activityService.EnrichAsync(Bare(profile), cancellationToken);

        // Still working out which social posts are the same post shared twice: come back next time rather than store
        // copies that are about to be merged.
        if (enriched.JudgingProgress != null)
        {
            return 0;
        }

        var items = ProfileFeed.ItemsFrom(profile.MemberKey, enriched);

        // ActivityCounts is only set when the platform activity loaded; without it the items are just the ones added by
        // hand, and deleting what's missing would empty the member's feed.
        var platformLoaded = enriched.ActivityCounts != null;
        var added = await feedStore.SyncMemberAsync(profile.MemberKey, items, removeMissing: platformLoaded, nowUtc, cancellationToken);

        if (profileStore != null)
        {
            var isTeammate = await IsTeammateAsync(profile, enriched.IsTeammate, platformLoaded, isInHqGroup, logger);
            if (isTeammate is { } value && value != profile.IsTeammate)
            {
                await profileStore.SetTeammateAsync(profile.MemberKey, value, cancellationToken);
            }
        }

        if (previews != null)
        {
            await WarmUpPreviewsAsync(previews, enriched, nowUtc, logger, cancellationToken);
        }

        return added;
    }

    /// <summary>
    /// Fetches the previews of the member's newest feed items, so their cards on the activity block have pictures. The
    /// preview service does a few at a time (newest first) and keeps what it found, so later runs carry on where this
    /// one stopped; a failure only means fewer pictures for now.
    /// </summary>
    /// <summary>
    /// Whether the member works at Umbraco HQ: in the <see cref="HqMemberGroup"/> member group (for people the platform
    /// doesn't know), or marked as a teammate by the platform. Null when it can't be told (platform down and not in the
    /// group, or the group couldn't be read), so what was known is kept.
    /// </summary>
    private static async Task<bool?> IsTeammateAsync(
        VisibleProfile profile, bool platformTeammate, bool platformLoaded, Func<Guid, Task<bool>>? isInHqGroup, ILogger? logger)
    {
        var inGroup = false;
        if (isInHqGroup != null)
        {
            try
            {
                inGroup = await isInHqGroup(profile.MemberKey);
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Could not read the member groups of {Handle}", profile.Handle);
                return null;
            }
        }

        if (inGroup) return true;
        return platformLoaded ? platformTeammate : null;
    }

    private static async Task WarmUpPreviewsAsync(
        ProfileTimelinePreviewService previews,
        CommunityProfile enriched,
        DateTime nowUtc,
        ILogger? logger,
        CancellationToken cancellationToken)
    {
        var since = nowUtc.AddDays(-CommunityActivityPictureService.WarmUpDays);
        var recent = ProfileFeed.StoredEntries(enriched)
            .Where(e => ProfileFeed.IsIncluded(e) && e.OwnImageUrl == null && e.Date.UtcDateTime >= since && e.Date.UtcDateTime <= nowUtc)
            .Where(ProfileTimelinePreviewService.WantsCard)
            .OrderByDescending(e => e.Date)
            .ToList();
        if (recent.Count == 0)
        {
            return;
        }

        try
        {
            await previews.AddCardsAsync(recent, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Could not fetch previews for the activity feed items of {Handle}", enriched.Handle);
        }
    }

    /// <summary>A profile with nothing but the handle and name, for <see cref="ProfileActivityService.EnrichAsync"/> to fill.</summary>
    internal static CommunityProfile Bare(VisibleProfile profile) =>
        new(
            Handle: profile.Handle,
            PlatformId: null,
            Identity: new ProfileIdentity(profile.Name, profile.Headline, null, null, null, null, false, [], profile.Handle, null, [], false),
            BlogPosts: [],
            Videos: [],
            ForumPosts: [],
            Packages: [],
            Talks: [],
            Badges: [],
            SocialPosts: [],
            Meetups: []);
}

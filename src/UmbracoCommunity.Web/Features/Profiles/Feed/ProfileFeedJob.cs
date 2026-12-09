using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Infrastructure.BackgroundJobs;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// Fills the community activity feed. Every <see cref="RunPeriod"/> it goes through the finished, shown profiles, reads
/// each one's activity as their profile timeline does (<see cref="ProfileActivityService"/>, which caches it per member)
/// and stores the items <see cref="ProfileFeed.IsStored"/> lets in, marking those <see cref="ProfileFeed.IsIncluded"/> puts in
/// the feed (<see cref="ProfileFeedStore.SyncMemberAsync"/>; the rest only order the profile directory).
/// Items no longer in a member's activity are deleted, but only when it could be loaded: with the external content
/// platform down, nothing is deleted. Only the scheduling publisher (or a single server) runs it. Nothing here decides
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
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                profiles = await scope.ServiceProvider.GetRequiredService<MemberProfileStore>().ListVisibleAsync(ct: cancellationToken);
            }

            int added = 0, failed = 0;
            foreach (var profile in profiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    // A scope per member keeps what each one loads from piling up over a long run.
                    await using var scope = scopeFactory.CreateAsyncScope();
                    added += await SyncAsync(scope.ServiceProvider, profile, cancellationToken);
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

    private Task<int> SyncAsync(IServiceProvider services, VisibleProfile profile, CancellationToken cancellationToken) =>
        SyncProfileAsync(
            services.GetRequiredService<ProfileActivityService>(),
            services.GetRequiredService<ProfileFeedStore>(),
            profile,
            timeProvider.GetUtcNow().UtcDateTime,
            cancellationToken);

    /// <summary>Stores one member's feed items from their activity as their profile shows it. Returns how many were new.</summary>
    internal static async Task<int> SyncProfileAsync(
        ProfileActivityService activityService,
        ProfileFeedStore feedStore,
        VisibleProfile profile,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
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
        return await feedStore.SyncMemberAsync(profile.MemberKey, items, removeMissing: platformLoaded, nowUtc, cancellationToken);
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

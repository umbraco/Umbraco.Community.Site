using Microsoft.Extensions.Caching.Memory;
using UmbracoCommunity.BlogAnnouncements.Suppression;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// When members were last active, for ordering the profile directory: the date of each member's newest stored activity
/// item (<see cref="ProfileFeedJob"/>, any activity: issues and routine package releases count too, not only what the
/// community activity feed shows) that <see cref="ProfileFeed.IsShown(ProfileFeedActivityDate, ProfileFeedMemberChoices, IReadOnlySet{Guid}, IReadOnlySet{string})"/>
/// lets through with their current choices, not dated in the future. Only when, never how much: a portfolio is not a scoreboard.
/// </summary>
/// <remarks>
/// <para>
/// The newest <see cref="PerSection"/> items of every member's sections are read in one query and cached for
/// <see cref="CacheDuration"/>, as the table only changes when <see cref="ProfileFeedJob"/> runs (which clears the cache on
/// its own server). Members' choices, suppressed blog posts and which added activity is shown are read on every call, so
/// hiding something takes effect at once. Only a member with none of their cached items shown but more stored in some
/// section has all their items read, so a hidden or rejected item never decides the order.
/// </para>
/// <para>Whether the profiles themselves may be listed is the caller's check.</para>
/// </remarks>
public sealed class ProfileRecencyService(
    ProfileFeedStore store,
    ISuppressedBlogPosts suppressedBlogPosts,
    IMemoryCache cache,
    TimeProvider timeProvider)
{
    /// <summary>How many of each section's newest items are read and cached.</summary>
    internal const int PerSection = 3;

    /// <summary>
    /// How long the newest items are cached. Servers that don't run <see cref="ProfileFeedJob"/> only notice its changes,
    /// and items dated in the future only become due, after this.
    /// </summary>
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);

    internal const string CacheKey = "ProfileRecency:NewestPerSection";

    /// <summary>Forgets the cached items, so the next call reads what <see cref="ProfileFeedJob"/> just stored.</summary>
    public static void ClearCache(IMemoryCache cache) => cache.Remove(CacheKey);

    /// <summary>When each of these members was last active; members with no shown activity are left out.</summary>
    public async Task<IReadOnlyDictionary<Guid, DateTime>> GetLastActiveAsync(
        IReadOnlyCollection<Guid> memberKeys,
        CancellationToken cancellationToken = default)
    {
        var lastActive = new Dictionary<Guid, DateTime>();
        if (memberKeys.Count == 0)
        {
            return lastActive;
        }

        var wanted = memberKeys as IReadOnlySet<Guid> ?? memberKeys.ToHashSet();
        var newest = (await GetNewestPerSectionAsync(cancellationToken)).Where(i => wanted.Contains(i.MemberKey)).ToList();
        if (newest.Count == 0)
        {
            return lastActive;
        }

        var suppressed = suppressedBlogPosts.GetSuppressedPostIds();
        var choices = await store.GetChoicesAsync([.. newest.Select(i => i.MemberKey).Distinct()], cancellationToken);
        await FindLastActiveAsync(newest);

        var readFurther = newest
            .Where(i => !lastActive.ContainsKey(i.MemberKey))
            .GroupBy(i => (i.MemberKey, i.Group))
            .Where(g => g.Count() >= PerSection)
            .Select(g => g.Key.MemberKey)
            .ToHashSet();
        if (readFurther.Count > 0)
        {
            await FindLastActiveAsync(await store.ListAllOfMembersAsync(readFurther, timeProvider.GetUtcNow().UtcDateTime, cancellationToken));
        }

        return lastActive;

        // Items are newest first, so a member's first shown one is their newest.
        async Task FindLastActiveAsync(IReadOnlyList<ProfileFeedActivityDate> items)
        {
            var shownAdded = await store.GetShownAddedActivityIdsAsync(items.Select(i => i.ActivityId), cancellationToken);
            foreach (var item in items)
            {
                if (!lastActive.ContainsKey(item.MemberKey)
                    && ProfileFeed.IsShown(item, choices.GetValueOrDefault(item.MemberKey, ProfileFeedMemberChoices.None), suppressed, shownAdded))
                {
                    lastActive[item.MemberKey] = item.DateUtc;
                }
            }
        }
    }

    private async Task<IReadOnlyList<ProfileFeedActivityDate>> GetNewestPerSectionAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(CacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            return await store.ListNewestPerSectionAsync(timeProvider.GetUtcNow().UtcDateTime, PerSection, cancellationToken);
        }) ?? [];
}

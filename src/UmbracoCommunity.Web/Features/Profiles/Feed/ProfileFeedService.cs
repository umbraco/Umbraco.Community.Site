using UmbracoCommunity.BlogAnnouncements.Suppression;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// Reads the community activity feed of a tenant from what <see cref="ProfileFeedJob"/> stored, checking everything
/// that decides visibility as it reads, so hiding a profile, a section or an item, rejecting a source, removing activity
/// added by hand or suppressing a blog post takes it out of the feed at once:
/// <list type="bullet">
/// <item>the person's profile is one <see cref="VisibleProfilesService"/> lists on the tenant (so the tenant shows
/// profiles, the profile is shown and the member area is open to them) and they haven't left the directory
/// (<see cref="VisibleProfile.IsListedInDirectory"/>), and they don't work at Umbraco HQ
/// (<see cref="VisibleProfile.IsTeammate"/>, as <see cref="ProfileFeedJob"/> last read it from the content platform), and</item>
/// <item>the item passes <see cref="ProfileFeed.IsShown"/> with their current choices.</item>
/// </list>
/// Items dated in the future (an event still to come) wait until their day. Pages always end with a whole day, so an
/// entry ("merged 4 pull requests") is never split across two pages.
/// <para>
/// The rows come from one query (<see cref="ProfileFeedStore.ListAsync"/>), and for the first page from
/// <see cref="ProfileFeedRowCache"/> (kept a minute), so the block doesn't read the table on every page view; who and what
/// may be shown is still checked on every request, with one query for the members' choices and one for activity added by
/// hand per <see cref="BatchSize"/> rows looked at.
/// </para>
/// </summary>
public sealed class ProfileFeedService(
    VisibleProfilesService visibleProfiles,
    ProfileFeedStore store,
    ISuppressedBlogPosts suppressedBlogPosts,
    ProfileAvatarUrlResolver avatarUrlResolver,
    TimeProvider timeProvider,
    ProfileFeedRowCache? rowCache = null)
{
    /// <summary>How many rows are checked at a time while filling a page.</summary>
    internal const int BatchSize = 200;

    /// <summary>The most rows a page reads, so a long run of items that can't be shown can't make a page read everything.</summary>
    internal const int MaxRowsPerPage = 2000;

    /// <summary>
    /// About <paramref name="pageSize"/> entries of <paramref name="tenant"/>'s feed, newest first, before the day
    /// <paramref name="before"/> (UTC) when given, only of the sections in <paramref name="onlySections"/> when it has any
    /// (all but blog posts for a block on a page that already lists them, say).
    /// </summary>
    public async Task<ProfileFeedPage> GetPageAsync(
        ProfileTenant tenant,
        DateOnly? before,
        int pageSize,
        CancellationToken cancellationToken = default,
        IReadOnlyCollection<string>? onlySections = null)
    {
        var people = (await visibleProfiles.ListAsync(tenant, cancellationToken: cancellationToken))
            .Where(p => p.IsListedInDirectory && !p.IsTeammate)
            .ToDictionary(p => p.MemberKey);
        if (people.Count == 0)
        {
            return ProfileFeedPage.Empty;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime? beforeUtc = before is { } day ? day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) : null;
        var suppressed = suppressedBlogPosts.GetSuppressedPostIds();
        var choices = new Dictionary<Guid, ProfileFeedMemberChoices>();
        var persons = new Dictionary<Guid, ProfileFeedPerson>();

        var shown = new List<(ProfileFeedPerson, ProfileFeedItem)>();
        var entryKeys = new HashSet<(Guid, string, DateOnly)>();
        DateOnly? lastDay = null;
        var hasMore = false;
        var allRows = await ReadRowsAsync(nowUtc, beforeUtc, onlySections, cancellationToken);

        foreach (var rows in allRows.Chunk(BatchSize))
        {
            var newMembers = rows.Select(r => r.Item.MemberKey).Distinct().Where(k => people.ContainsKey(k) && !choices.ContainsKey(k)).ToList();
            foreach (var (key, memberChoices) in await store.GetChoicesAsync(newMembers, cancellationToken))
            {
                choices[key] = memberChoices;
            }

            var shownAdded = await store.GetShownAddedActivityIdsAsync(rows.Select(r => r.Item.ActivityId), cancellationToken);

            foreach (var row in rows)
            {
                var item = row.Item;
                var itemDay = DateOnly.FromDateTime(item.DateUtc);

                // The page is full: finish its last day, then stop at the first older item.
                if (entryKeys.Count >= pageSize && lastDay is { } last && itemDay < last)
                {
                    hasMore = true;
                    break;
                }

                if (!people.TryGetValue(item.MemberKey, out var profile)
                    || !ProfileFeed.IsShown(item, choices.GetValueOrDefault(item.MemberKey, ProfileFeedMemberChoices.None), suppressed, shownAdded))
                {
                    continue;
                }

                if (!persons.TryGetValue(profile.MemberKey, out var person))
                {
                    person = new ProfileFeedPerson(
                        profile.MemberKey,
                        profile.Name,
                        tenant.ProfileUrl(profile.Slug) ?? string.Empty,
                        avatarUrlResolver.Resolve(profile.AvatarMediaKey, profile.Handle, 96));
                    persons[profile.MemberKey] = person;
                }

                shown.Add((person, item));
                entryKeys.Add((item.MemberKey, item.Group, itemDay));
                lastDay = itemDay;
            }

            if (hasMore)
            {
                break;
            }
        }

        // Stopped by the read limit with more rows left: carry on from the last day next time.
        if (!hasMore && allRows.Count >= MaxRowsPerPage && lastDay != null)
        {
            hasMore = true;
        }

        return new ProfileFeedPage(ProfileFeed.Group(shown), hasMore ? lastDay : null);
    }

    /// <summary>The rows a page looks at: from the cache for the first page, read straight away for later ones.</summary>
    private Task<IReadOnlyList<ProfileFeedRow>> ReadRowsAsync(
        DateTime nowUtc,
        DateTime? beforeUtc,
        IReadOnlyCollection<string>? onlySections,
        CancellationToken cancellationToken)
    {
        if (rowCache == null || beforeUtc != null)
        {
            return store.ListAsync(nowUtc, beforeUtc, MaxRowsPerPage, cancellationToken, onlySections);
        }

        // The cached rows were read up to a minute ago, so they hold nothing dated after now.
        var key = onlySections is { Count: > 0 }
            ? string.Join('|', onlySections.Order(StringComparer.Ordinal).Distinct(StringComparer.Ordinal))
            : "*";
        return rowCache.GetAsync(
            key,
            ct => store.ListAsync(timeProvider.GetUtcNow().UtcDateTime, null, MaxRowsPerPage, ct, onlySections),
            cancellationToken);
    }
}

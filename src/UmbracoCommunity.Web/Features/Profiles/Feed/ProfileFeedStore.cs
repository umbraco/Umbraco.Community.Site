using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// The <c>ProfileFeedItems</c> table: written by <see cref="ProfileFeedJob"/>, read by <see cref="ProfileFeedService"/>.
/// A new <see cref="MemberProfilesDbContext"/> per call, like <see cref="MemberProfileStore"/>. A member's rows are
/// deleted with their account (<see cref="MemberProfileStore.DeleteAsync"/>).
/// </summary>
public class ProfileFeedStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
{
    /// <summary>
    /// Brings a member's stored items in line with <paramref name="current"/>: new items are added (first seen
    /// <paramref name="nowUtc"/>), changed ones updated, and, with <paramref name="removeMissing"/>, the ones
    /// <see cref="ProfileFeed.Removed"/> says are gone are deleted. Returns how many were added.
    /// </summary>
    public async Task<int> SyncMemberAsync(
        Guid memberKey,
        IReadOnlyList<ProfileFeedItem> current,
        bool removeMissing,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var rows = await context.ProfileFeedItems.Where(f => f.MemberKey == memberKey).ToListAsync(ct);
        var byId = rows.ToDictionary(r => r.ActivityId, StringComparer.Ordinal);

        var added = 0;
        foreach (var item in current)
        {
            if (!byId.TryGetValue(item.ActivityId, out var row))
            {
                row = new ProfileFeedItemEntity { MemberKey = memberKey, ActivityId = item.ActivityId, FirstSeenUtc = nowUtc, UpdatedUtc = nowUtc };
                Copy(item, row);
                context.ProfileFeedItems.Add(row);
                byId[item.ActivityId] = row;
                added++;
            }
            else if (!Same(item, row))
            {
                Copy(item, row);
                row.UpdatedUtc = nowUtc;
            }
        }

        if (removeMissing)
        {
            var removed = ProfileFeed.Removed(rows.Select(ToItem).ToList(), current).Select(r => r.ActivityId).ToHashSet(StringComparer.Ordinal);
            context.ProfileFeedItems.RemoveRange(rows.Where(r => removed.Contains(r.ActivityId)));
        }

        await context.SaveChangesAsync(ct);
        return added;
    }

    /// <summary>
    /// Up to <paramref name="take"/> feed items (<see cref="ProfileFeedItem.InFeed"/>), newest first (by date, then by row), dated no later than <paramref name="nowUtc"/>
    /// and before <paramref name="beforeUtc"/> when given, of members whose profile is finished and shown (the database part
    /// of <see cref="VisibleProfilesService"/>; the caller still checks the rest). <paramref name="after"/> continues after
    /// the last item of the previous call. Only sections in <paramref name="onlySections"/>, when it has any.
    /// </summary>
    public async Task<IReadOnlyList<ProfileFeedRow>> ListAsync(
        DateTime nowUtc,
        DateTime? beforeUtc,
        ProfileFeedRow? after,
        int take,
        CancellationToken ct = default,
        IReadOnlyCollection<string>? onlySections = null)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var shownMembers = context.MemberProfiles
            .Where(p => p.IsProfileVisible && p.OnboardingStatus == OnboardingStatus.Completed)
            .Select(p => p.MemberKey);

        var query = context.ProfileFeedItems
            .AsNoTracking()
            .Where(f => f.InFeed && shownMembers.Contains(f.MemberKey) && f.DateUtc <= nowUtc);

        if (beforeUtc is { } before)
        {
            query = query.Where(f => f.DateUtc < before);
        }

        if (onlySections is { Count: > 0 })
        {
            var only = onlySections.ToList();
            query = query.Where(f => only.Contains(f.Group));
        }

        if (after != null)
        {
            var date = after.Item.DateUtc;
            var id = after.Id;
            query = query.Where(f => f.DateUtc < date || (f.DateUtc == date && f.Id < id));
        }

        var rows = await query
            .OrderByDescending(f => f.DateUtc)
            .ThenByDescending(f => f.Id)
            .Take(take)
            .ToListAsync(ct);
        return [.. rows.Select(r => new ProfileFeedRow(r.Id, ToItem(r)))];
    }

    /// <summary>
    /// The sections the feed has items in (<see cref="ProfileFeedItem.InFeed"/>), for editors to pick from
    /// (<see cref="CommunityActivitySectionsDataSource"/>). Synchronous, as Contentment asks for its items that way.
    /// </summary>
    public IReadOnlyList<string> ListSections()
    {
        using var context = contextFactory.CreateDbContext();
        return context.ProfileFeedItems.AsNoTracking().Where(f => f.InFeed).Select(f => f.Group).Distinct().ToList();
    }

    /// <summary>
    /// The newest <paramref name="perSection"/> items of every member's every section, dated no later than
    /// <paramref name="nowUtc"/>, newest first: only what <see cref="ProfileFeed.IsShown"/> needs, picked in the database.
    /// For finding when each member was last active (<see cref="ProfileRecencyService"/>).
    /// </summary>
    public async Task<IReadOnlyList<ProfileFeedActivityDate>> ListNewestPerSectionAsync(
        DateTime nowUtc,
        int perSection,
        CancellationToken ct = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var dated = context.ProfileFeedItems.AsNoTracking().Where(f => f.DateUtc <= nowUtc);
        var rows = await dated
            .Select(f => new { f.MemberKey, f.Group })
            .Distinct()
            .SelectMany(section => dated
                .Where(f => f.MemberKey == section.MemberKey && f.Group == section.Group)
                .OrderByDescending(f => f.DateUtc)
                .ThenByDescending(f => f.Id)
                .Take(perSection))
            .Select(f => new { f.Id, f.MemberKey, f.ActivityId, f.Group, f.Url, f.DateUtc })
            .ToListAsync(ct);
        return [.. rows
            .OrderByDescending(r => r.DateUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new ProfileFeedActivityDate(r.MemberKey, r.ActivityId, r.Group, r.Url, DateTime.SpecifyKind(r.DateUtc, DateTimeKind.Utc)))];
    }

    /// <summary>All items of these members dated no later than <paramref name="nowUtc"/>, newest first, like <see cref="ListNewestPerSectionAsync"/>.</summary>
    public async Task<IReadOnlyList<ProfileFeedActivityDate>> ListAllOfMembersAsync(
        IReadOnlyCollection<Guid> memberKeys,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        if (memberKeys.Count == 0)
        {
            return [];
        }

        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var rows = await context.ProfileFeedItems
            .AsNoTracking()
            .Where(f => memberKeys.Contains(f.MemberKey) && f.DateUtc <= nowUtc)
            .OrderByDescending(f => f.DateUtc)
            .ThenByDescending(f => f.Id)
            .Select(f => new { f.MemberKey, f.ActivityId, f.Group, f.Url, f.DateUtc })
            .ToListAsync(ct);
        return [.. rows.Select(r => new ProfileFeedActivityDate(r.MemberKey, r.ActivityId, r.Group, r.Url, DateTime.SpecifyKind(r.DateUtc, DateTimeKind.Utc)))];
    }

    /// <summary>The choices of these members that keep items off their profile (and so out of the feed), by member key.</summary>
    public async Task<IReadOnlyDictionary<Guid, ProfileFeedMemberChoices>> GetChoicesAsync(
        IReadOnlyCollection<Guid> memberKeys,
        CancellationToken ct = default)
    {
        if (memberKeys.Count == 0)
        {
            return new Dictionary<Guid, ProfileFeedMemberChoices>();
        }

        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var profiles = await context.MemberProfiles
            .AsNoTracking()
            .Where(p => memberKeys.Contains(p.MemberKey))
            .Select(p => new { p.MemberKey, p.HiddenSections, p.HiddenActivityIds })
            .ToListAsync(ct);
        var rejected = (await context.ProfileMatches
                .AsNoTracking()
                .Where(m => m.State == ProfileMatchState.Rejected && memberKeys.Contains(m.MemberProfile!.MemberKey))
                .Select(m => new { m.MemberProfile!.MemberKey, m.SourceUrl })
                .ToListAsync(ct))
            .ToLookup(m => m.MemberKey, m => m.SourceUrl);

        return profiles.ToDictionary(
            p => p.MemberKey,
            p => new ProfileFeedMemberChoices(
                new HashSet<string>(p.HiddenSections, StringComparer.OrdinalIgnoreCase),
                new HashSet<string>(p.HiddenActivityIds, StringComparer.Ordinal),
                [.. rejected[p.MemberKey]]));
    }

    /// <summary>Which of these ids of activity added by hand (see <see cref="ProfileActivityEntry.ActivityId"/>) are shown on their member's profile.</summary>
    public async Task<IReadOnlySet<string>> GetShownAddedActivityIdsAsync(IEnumerable<string> activityIds, CancellationToken ct = default)
    {
        var entryIds = activityIds
            .Where(ProfileActivityEntry.IsActivityId)
            .Select(ProfileActivityEntry.EntryId)
            .OfType<int>()
            .Distinct()
            .ToList();
        if (entryIds.Count == 0)
        {
            return new HashSet<string>();
        }

        await using var context = await contextFactory.CreateDbContextAsync(ct);
        var shown = await context.MemberActivityEntries
            .AsNoTracking()
            .Where(e => entryIds.Contains(e.Id) && e.State == ActivityEntryState.Verified)
            .Select(e => e.Id)
            .ToListAsync(ct);
        return shown.Select(ProfileActivityEntry.ActivityId).ToHashSet(StringComparer.Ordinal);
    }

    private static ProfileFeedItem ToItem(ProfileFeedItemEntity r) =>
        new(r.MemberKey, r.ActivityId, r.Group, r.IconKey, r.Title, r.Url, r.Meta, r.ImageUrl, DateTime.SpecifyKind(r.DateUtc, DateTimeKind.Utc), r.InFeed, r.PreviewSourceUrl);

    private static bool Same(ProfileFeedItem item, ProfileFeedItemEntity row) =>
        row.Group == item.Group
        && row.IconKey == item.IconKey
        && row.Title == item.Title
        && row.Url == item.Url
        && row.Meta == item.Meta
        && row.ImageUrl == item.ImageUrl
        && row.DateUtc == item.DateUtc
        && row.InFeed == item.InFeed
        && row.PreviewSourceUrl == item.PreviewSourceUrl;

    private static void Copy(ProfileFeedItem item, ProfileFeedItemEntity row)
    {
        row.Group = item.Group;
        row.IconKey = item.IconKey;
        row.Title = item.Title;
        row.Url = item.Url;
        row.Meta = item.Meta;
        row.ImageUrl = item.ImageUrl;
        row.DateUtc = item.DateUtc;
        row.InFeed = item.InFeed;
        row.PreviewSourceUrl = item.PreviewSourceUrl;
    }
}

/// <summary>A stored item with its row id, which orders items of the same date when paging.</summary>
public sealed record ProfileFeedRow(int Id, ProfileFeedItem Item);

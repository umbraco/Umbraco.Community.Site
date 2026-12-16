using Microsoft.EntityFrameworkCore;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.Profiles.Slugs;

namespace UmbracoCommunity.Web.Features.Profiles.Data;

/// <summary>
/// Data access layer for member profiles and feeds. Mirrors <c>BlockRestrictionStore</c>'s
/// shape (a new <see cref="MemberProfilesDbContext"/> per call via <see cref="IDbContextFactory{TContext}"/>).
/// No caching: this data isn't on a hot per-page-render path (unlike block restrictions),
/// so reads always reflect the latest write.
/// </summary>
public class MemberProfileStore
{
    private readonly IDbContextFactory<MemberProfilesDbContext> _contextFactory;

    public MemberProfileStore(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<MemberProfileEntity?> GetByMemberKeyAsync(Guid memberKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.MemberProfiles
            .Include(p => p.Feeds)
            .Include(p => p.PinnedItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
    }

    /// <summary>Looks up a profile by its cached GitHub handle — used by the public profile provider.</summary>
    public async Task<MemberProfileEntity?> GetByHandleAsync(string handle, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.MemberProfiles
            .Include(p => p.Feeds)
            .Include(p => p.PinnedItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.GitHubHandle.ToLower() == handle.ToLower(), ct);
    }

    /// <summary>
    /// Every profile that finished onboarding and is shown. With <paramref name="searchWords"/> (lower-case), only those
    /// whose name, address, GitHub handle or headline contains every word; with <paramref name="memberKeys"/>, only those
    /// members' profiles. Only the database part of the rule: list
    /// profiles through <see cref="VisibleProfilesService"/>, which adds the tenant and member area checks.
    /// </summary>
    public async Task<IReadOnlyList<VisibleProfile>> ListVisibleAsync(
        IReadOnlyList<string>? searchWords = null,
        IReadOnlyCollection<Guid>? memberKeys = null,
        CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var query = context.MemberProfiles
            .AsNoTracking()
            .Where(p => p.IsProfileVisible && p.OnboardingStatus == OnboardingStatus.Completed);

        if (memberKeys != null)
        {
            query = query.Where(p => memberKeys.Contains(p.MemberKey));
        }

        foreach (var word in searchWords ?? [])
        {
            query = query.Where(p =>
                (p.DisplayNameOverride ?? p.DisplayName).ToLower().Contains(word)
                || p.Slug.ToLower().Contains(word)
                || p.GitHubHandle.ToLower().Contains(word)
                || (p.Headline != null && p.Headline.ToLower().Contains(word)));
        }

        var rows = await query
            .Select(p => new { p.MemberKey, p.GitHubHandle, p.Slug, p.DisplayName, p.DisplayNameOverride, p.Headline, p.AvatarMediaKey, p.UpdatedUtc, p.IsListedInDirectory, p.IsTeammate })
            .ToListAsync(ct);
        return [.. rows.Select(r => new VisibleProfile(
            r.MemberKey,
            r.GitHubHandle,
            r.Slug,
            ProfileText.Normalize(r.DisplayNameOverride) ?? r.DisplayName,
            ProfileText.Normalize(r.Headline),
            r.AvatarMediaKey,
            r.UpdatedUtc,
            r.IsListedInDirectory,
            r.IsTeammate))];
    }

    /// <summary>
    /// Finds whose profile an address belongs to: a profile's current address first, then a GitHub handle whose profile
    /// has another address now (the one redirect there is). Null when it is neither, which the profile page treats like a
    /// handle without a profile. An address a member chose and later left is nobody's until someone takes it.
    /// </summary>
    public async Task<ProfileSlugMatch?> ResolveSlugAsync(string slug, CancellationToken ct = default)
    {
        var lower = slug.ToLower();
        await using var context = await _contextFactory.CreateDbContextAsync(ct);

        var current = await context.MemberProfiles
            .AsNoTracking()
            .Where(p => p.Slug.ToLower() == lower)
            .Select(p => new { p.GitHubHandle, p.Slug, IsVisible = p.IsProfileVisible && p.OnboardingStatus == OnboardingStatus.Completed })
            .FirstOrDefaultAsync(ct);
        if (current != null)
        {
            return new ProfileSlugMatch(current.GitHubHandle, current.Slug, IsCurrent: true, current.IsVisible);
        }

        var byHandle = await context.MemberProfiles
            .AsNoTracking()
            .Where(p => p.GitHubHandle.ToLower() == lower)
            .Select(p => new { p.GitHubHandle, p.Slug, IsVisible = p.IsProfileVisible && p.OnboardingStatus == OnboardingStatus.Completed })
            .FirstOrDefaultAsync(ct);
        return byHandle != null ? new ProfileSlugMatch(byHandle.GitHubHandle, byHandle.Slug, IsCurrent: false, byHandle.IsVisible) : null;
    }

    /// <summary>True when an address is used by a member other than the one with <paramref name="memberKey"/>.</summary>
    public async Task<bool> IsSlugTakenAsync(string slug, Guid memberKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var profileId = await context.MemberProfiles
            .Where(p => p.MemberKey == memberKey)
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync(ct);
        return await IsSlugTakenAsync(context, slug, profileId, ct);
    }

    /// <summary>
    /// Gives the member's profile a new address. The address it leaves is free for anyone to take straight away and
    /// stops leading here; the GitHub handle always keeps redirecting to the current address. An address is taken when
    /// another member has it as their address or as their GitHub handle; the member's own handle is always theirs.
    /// </summary>
    public async Task<(ProfileSlugChange Result, MemberProfileEntity? Profile)> ChangeSlugAsync(Guid memberKey, string slug, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null)
        {
            return (ProfileSlugChange.NoProfile, null);
        }

        // Going back to the handle keeps the handle's own case; any other address is stored as given (lower-case).
        var newSlug = ProfileSlug.AreSame(slug, entity.GitHubHandle) ? entity.GitHubHandle : slug;

        if (newSlug == entity.Slug)
        {
            if (entity.SlugNeedsChoosing)
            {
                entity.SlugNeedsChoosing = false;
                await context.SaveChangesAsync(ct);
            }

            return (ProfileSlugChange.Unchanged, entity);
        }

        if (await IsSlugTakenAsync(context, newSlug, entity.Id, ct))
        {
            return (ProfileSlugChange.Taken, entity);
        }

        entity.Slug = newSlug;
        entity.SlugNeedsChoosing = false;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return (ProfileSlugChange.Changed, entity);
    }

    private static async Task<bool> IsSlugTakenAsync(MemberProfilesDbContext context, string slug, int? exceptProfileId, CancellationToken ct)
    {
        var lower = slug.ToLower();
        return await context.MemberProfiles
            .Where(p => exceptProfileId == null || p.Id != exceptProfileId)
            .AnyAsync(p => p.Slug.ToLower() == lower || p.GitHubHandle.ToLower() == lower, ct);
    }

    /// <summary>
    /// Idempotently creates (on first call) or fetches the member's profile row, marking onboarding in progress. A row
    /// created for a handle that still has a <see cref="DeletedAccountEntity"/> note (a member who deleted their account
    /// and signed up again) starts with <see cref="MemberProfileEntity.PlatformLookupPaused"/> set.
    /// </summary>
    public async Task<MemberProfileEntity> GetOrStartOnboardingAsync(Guid memberKey, string gitHubHandle, string displayName, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        var now = DateTime.UtcNow;

        if (entity == null)
        {
            // The profile's address starts as the GitHub handle. When another member already has it as their address,
            // this member gets a stand-in and is asked to choose their own.
            var slug = gitHubHandle;
            var needsChoosing = false;
            if (await IsSlugTakenAsync(context, gitHubHandle, exceptProfileId: null, ct))
            {
                needsChoosing = true;
                foreach (var alternative in ProfileSlug.Alternatives(gitHubHandle))
                {
                    if (!await IsSlugTakenAsync(context, alternative, exceptProfileId: null, ct))
                    {
                        slug = alternative;
                        break;
                    }
                }
            }

            entity = new MemberProfileEntity
            {
                MemberKey = memberKey,
                GitHubHandle = gitHubHandle,
                Slug = slug,
                SlugNeedsChoosing = needsChoosing,
                DisplayName = displayName,
                OnboardingStatus = OnboardingStatus.InProgress,
                // New profiles start hidden until the member chooses to show them.
                IsProfileVisible = false,
                OnboardingStartedUtc = now,
                CreatedUtc = now,
                UpdatedUtc = now,
                PlatformLookupPaused = await IsDeletedAccountAsync(context, gitHubHandle, ct),
            };
            context.MemberProfiles.Add(entity);
            await context.SaveChangesAsync(ct);
        }

        return entity;
    }

    /// <summary>
    /// True when the external content platform must not be asked about <paramref name="handle"/>: their profile has
    /// <see cref="MemberProfileEntity.PlatformLookupPaused"/> set or, while they have no profile row yet (signing up
    /// again, before onboarding creates it), the handle still has a <see cref="DeletedAccountEntity"/> note.
    /// </summary>
    public async Task<bool> IsPlatformLookupPausedAsync(string handle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handle)) return false;

        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var lower = handle.ToLower();
        var paused = await context.MemberProfiles
            .AsNoTracking()
            .Where(p => p.GitHubHandle.ToLower() == lower)
            .Select(p => (bool?)p.PlatformLookupPaused)
            .FirstOrDefaultAsync(ct);
        return paused ?? await IsDeletedAccountAsync(context, handle, ct);
    }

    /// <summary>
    /// Lets the external content platform be asked about the member again (clears
    /// <see cref="MemberProfileEntity.PlatformLookupPaused"/>): they started adding links or activity themselves. True
    /// when it was paused, false when it wasn't or the profile doesn't exist.
    /// </summary>
    public async Task<bool> ResumePlatformLookupAsync(int memberProfileId, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.Id == memberProfileId, ct);
        if (entity is not { PlatformLookupPaused: true }) return false;

        // Not a change to what the profile shows, so UpdatedUtc (the profile's last change) stays.
        entity.PlatformLookupPaused = false;
        await context.SaveChangesAsync(ct);
        return true;
    }

    private static Task<bool> IsDeletedAccountAsync(MemberProfilesDbContext context, string gitHubHandle, CancellationToken ct)
    {
        var lower = gitHubHandle.ToLower();
        return context.DeletedAccounts.AnyAsync(d => d.GitHubHandle.ToLower() == lower, ct);
    }

    /// <summary>
    /// Records that the member agreed to the privacy policy: when, and which version (see
    /// <see cref="MemberProfileEntity.PrivacyPolicyVersion"/>). Overwrites an earlier agreement, so the latest one is
    /// kept. Returns false when the member has no profile row.
    /// </summary>
    public async Task<bool> SetPrivacyPolicyAgreementAsync(Guid memberKey, DateTime acceptedUtc, string? version, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return false;

        entity.PrivacyPolicyAcceptedUtc = acceptedUtc;
        entity.PrivacyPolicyVersion = version;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Sets the member's own bio. Empty or whitespace-only text is stored as null, so no bio
    /// is shown. Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> UpdateBioAsync(Guid memberKey, string? bio, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.Bio = ProfileText.Normalize(bio);
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Sets the member's own headline. Empty or whitespace-only text is stored as null, so no
    /// headline is shown. Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> UpdateHeadlineAsync(Guid memberKey, string? headline, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.Headline = ProfileText.Normalize(headline);
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Sets the member's own display name, trimmed. A name is required, so empty or whitespace-only
    /// text throws (the API refuses it before calling this). Returns the updated row, or null when
    /// the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> UpdateDisplayNameAsync(Guid memberKey, string displayName, CancellationToken ct = default)
    {
        var name = ProfileText.Normalize(displayName)
            ?? throw new ArgumentException("A display name can't be empty.", nameof(displayName));

        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.DisplayNameOverride = name;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Sets the member's own display name, headline and bio, but only those that are still null, so
    /// text the member has already written is never overwritten. Empty or whitespace-only values leave
    /// the field null.
    /// Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> FillMissingProfileTextAsync(Guid memberKey, string? displayName, string? headline, string? bio, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.DisplayNameOverride ??= ProfileText.Normalize(displayName);
        entity.Headline ??= ProfileText.Normalize(headline);
        entity.Bio ??= ProfileText.Normalize(bio);
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Stores the bio and company fetched from the member's GitHub profile and when they were fetched. They are only a
    /// source to copy from (see <see cref="FillMissingProfileTextAsync"/>), never shown themselves.
    /// </summary>
    public async Task SetGitHubDefaultsAsync(Guid memberKey, string? gitHubBio, string? gitHubCompany, DateTime fetchedUtc, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return;

        entity.GitHubBio = gitHubBio;
        entity.GitHubCompany = gitHubCompany;
        entity.GitHubFetchedUtc = fetchedUtc;
        await context.SaveChangesAsync(ct);
    }

    public async Task UpdateAvatarAsync(Guid memberKey, Guid? avatarMediaKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return;

        entity.AvatarMediaKey = avatarMediaKey;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
    }

    /// <summary>Sets whether the member's profile is visible to everyone. Returns false when the member has no profile row.</summary>
    public async Task<bool> SetProfileVisibleAsync(Guid memberKey, bool isVisible, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return false;

        entity.IsProfileVisible = isVisible;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Records whether the content platform marks the member as a teammate (see <see cref="MemberProfileEntity.IsTeammate"/>).
    /// Writes only when it changed. Returns false when the member has no profile row.
    /// </summary>
    public async Task<bool> SetTeammateAsync(Guid memberKey, bool isTeammate, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return false;
        if (entity.IsTeammate == isTeammate) return true;

        entity.IsTeammate = isTeammate;
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Lists the member's profile in the profile directory or keeps it out. Their profile stays as public as it is.
    /// Returns false when the member has no profile row.
    /// </summary>
    public async Task<bool> SetListedInDirectoryAsync(Guid memberKey, bool isListed, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return false;

        entity.IsListedInDirectory = isListed;
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Replaces what the member has chosen their profile's activity sections show: the sections switched off,
    /// the hidden items, the pinned items (stored in the order given, each with its copy of the item), the activity
    /// graph switch and the timeline's preview card choices. Expects
    /// choices already checked by <see cref="ProfileDisplay.TryNormalize"/>. Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> SetDisplayChoicesAsync(Guid memberKey, ProfileDisplayChoices choices, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles
            .Include(p => p.PinnedItems)
            .FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.HiddenSections = [.. choices.HiddenSections];
        entity.HiddenActivityIds = [.. choices.HiddenActivityIds];

        context.MemberPinnedItems.RemoveRange(entity.PinnedItems);
        entity.PinnedItems = choices.Pins
            .Select((pin, index) => new MemberPinnedItemEntity
            {
                ActivityId = pin.ActivityId,
                Reason = pin.Reason,
                SortOrder = index + 1,
                Group = pin.Snapshot?.Group,
                Title = pin.Snapshot?.Title,
                Url = pin.Snapshot?.Url,
                Description = pin.Snapshot?.Description,
                DateUtc = pin.Snapshot?.Date?.UtcDateTime,
                Source = pin.Snapshot?.Source,
            })
            .ToList();

        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Replaces what the member's timeline highlights are made of. Expects choices already checked by
    /// <see cref="ProfileHighlights.TryNormalize"/>. Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> SetHighlightChoicesAsync(Guid memberKey, ProfileHighlightChoices choices, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.HighlightSections = choices.Sections is { } sections ? [.. sections] : null;
        entity.HighlightedActivityIds = [.. choices.ActivityIds];
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Replaces the forum badges the member chose to show on their profile. Expects ids already checked by
    /// <see cref="ForumBadges.ForumBadgeService.TryNormalizeChoice"/>. Returns the updated row, or null when the member has no profile row.
    /// </summary>
    public async Task<MemberProfileEntity?> SetShownForumBadgesAsync(Guid memberKey, IReadOnlyList<int> badgeIds, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        entity.ShownForumBadgeIds = [.. badgeIds];
        entity.UpdatedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    public async Task<MemberProfileEntity?> CompleteOnboardingAsync(Guid memberKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var entity = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null) return null;

        var now = DateTime.UtcNow;
        entity.OnboardingStatus = OnboardingStatus.Completed;
        entity.OnboardingCompletedUtc = now;
        entity.UpdatedUtc = now;
        await context.SaveChangesAsync(ct);
        return entity;
    }

    /// <summary>
    /// Deletes the member's profile row and everything stored with it: links, pinned items, activity they added by hand,
    /// link matches, their items in the community activity feed and their season cards (kept by member key, so deleted
    /// even when there is no profile row). Each is deleted explicitly rather than left to the database's cascades, and
    /// all of it in one <c>SaveChanges</c>, so one transaction: either everything goes or nothing does. Returns what the
    /// caller still has to clean up outside the database (the uploaded avatar, the pictures attached to activity and the
    /// cached share images of the season cards), or null when there was nothing to delete.
    /// </summary>
    public async Task<DeletedProfileFiles?> DeleteAsync(Guid memberKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var seasonCards = await context.SeasonCards.Where(c => c.MemberKey == memberKey).ToListAsync(ct);
        context.SeasonCards.RemoveRange(seasonCards);
        List<string> seasonCardShareIds = [.. seasonCards.Select(c => c.ShareId)];

        var entity = await context.MemberProfiles
            .Include(p => p.Feeds)
            .Include(p => p.PinnedItems)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (entity == null)
        {
            if (seasonCards.Count == 0) return null;

            await context.SaveChangesAsync(ct);
            return new DeletedProfileFiles(null, [], seasonCardShareIds);
        }

        var activityEntries = await context.MemberActivityEntries.Where(e => e.MemberProfileId == entity.Id).ToListAsync(ct);
        var matches = await context.ProfileMatches.Where(m => m.MemberProfileId == entity.Id).ToListAsync(ct);
        var feedItems = await context.ProfileFeedItems.Where(f => f.MemberKey == memberKey).ToListAsync(ct);

        context.ProfileFeedItems.RemoveRange(feedItems);
        context.MemberActivityEntries.RemoveRange(activityEntries);
        context.ProfileMatches.RemoveRange(matches);
        context.MemberFeeds.RemoveRange(entity.Feeds);
        context.MemberPinnedItems.RemoveRange(entity.PinnedItems);
        context.MemberProfiles.Remove(entity);
        await context.SaveChangesAsync(ct);

        return new DeletedProfileFiles(
            entity.AvatarMediaKey,
            [.. activityEntries.Select(e => e.ImagePath).OfType<string>()],
            seasonCardShareIds);
    }

    public async Task<List<MemberFeedEntity>> GetActiveFeedsAsync(Guid memberKey, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.MemberFeeds
            .Where(f => f.MemberProfile!.MemberKey == memberKey && !f.IsRemoved)
            .OrderBy(f => f.SortOrder)
            .ThenBy(f => f.AddedUtc)
            .ThenBy(f => f.Id)
            .ToListAsync(ct);
    }

    public async Task<MemberFeedEntity?> AddFeedAsync(Guid memberKey, string platform, string url, LinkPreview? preview = null, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var profile = await context.MemberProfiles.FirstOrDefaultAsync(p => p.MemberKey == memberKey, ct);
        if (profile == null) return null;

        var highestOrder = await context.MemberFeeds
            .Where(f => f.MemberProfileId == profile.Id && !f.IsRemoved)
            .MaxAsync(f => (int?)f.SortOrder, ct) ?? 0;

        var feed = new MemberFeedEntity
        {
            MemberProfileId = profile.Id,
            Platform = platform,
            Url = url,
            AddedUtc = DateTime.UtcNow,
            SortOrder = highestOrder + 1,
        };
        ApplyPreview(feed, preview);
        context.MemberFeeds.Add(feed);
        await context.SaveChangesAsync(ct);
        return feed;
    }

    /// <summary>Changes a link's platform name and address. A new address resets its sync state and replaces its preview.</summary>
    public async Task<MemberFeedEntity?> UpdateFeedAsync(Guid memberKey, int feedId, string platform, string url, LinkPreview? preview, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feed = await context.MemberFeeds
            .FirstOrDefaultAsync(f => f.Id == feedId && f.MemberProfile!.MemberKey == memberKey && !f.IsRemoved, ct);
        if (feed == null) return null;

        var urlChanged = !string.Equals(feed.Url, url, StringComparison.Ordinal);
        feed.Platform = platform;
        feed.Url = url;
        if (urlChanged)
        {
            feed.PlatformSyncStatus = FeedSyncStatus.Pending;
            feed.LastPlatformSyncAttemptUtc = null;
            feed.LastPlatformSyncError = null;
            ApplyPreview(feed, preview);
        }

        await context.SaveChangesAsync(ct);
        return feed;
    }

    /// <summary>
    /// Stores the order of the member's active links. <paramref name="orderedIds"/> must name each of them exactly once.
    /// </summary>
    public async Task<bool> ReorderFeedsAsync(Guid memberKey, IReadOnlyList<int> orderedIds, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feeds = await context.MemberFeeds
            .Where(f => f.MemberProfile!.MemberKey == memberKey && !f.IsRemoved)
            .ToListAsync(ct);

        if (orderedIds.Count != feeds.Count || orderedIds.Distinct().Count() != feeds.Count || feeds.Any(f => !orderedIds.Contains(f.Id)))
        {
            return false;
        }

        for (var position = 0; position < orderedIds.Count; position++)
        {
            feeds.First(f => f.Id == orderedIds[position]).SortOrder = position + 1;
        }

        await context.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Active links whose last preview check couldn't load them and that haven't been checked since
    /// <paramref name="checkedBeforeUtc"/>, longest-unchecked first, for <see cref="LinkPreviewRecheckJob"/>.
    /// </summary>
    public async Task<IReadOnlyList<FeedToRecheck>> GetUnreachableFeedsDueAsync(DateTime checkedBeforeUtc, int take, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        return await context.MemberFeeds
            .AsNoTracking()
            .Where(f => !f.IsRemoved
                && f.PreviewStatus == LinkPreviewStatus.Unreachable
                && (f.PreviewCheckedUtc == null || f.PreviewCheckedUtc < checkedBeforeUtc))
            .OrderBy(f => f.PreviewCheckedUtc)
            .ThenBy(f => f.Id)
            .Take(take)
            .Select(f => new FeedToRecheck(f.Id, f.Url))
            .ToListAsync(ct);
    }

    /// <summary>
    /// Stores a fresh preview for a link, unless it was removed or its address changed while the page was being read.
    /// </summary>
    public async Task<bool> RefreshFeedPreviewAsync(int feedId, string url, LinkPreview preview, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feed = await context.MemberFeeds.FirstOrDefaultAsync(f => f.Id == feedId && !f.IsRemoved, ct);
        if (feed == null || !string.Equals(feed.Url, url, StringComparison.Ordinal))
        {
            return false;
        }

        ApplyPreview(feed, preview);
        await context.SaveChangesAsync(ct);
        return true;
    }

    private static void ApplyPreview(MemberFeedEntity feed, LinkPreview? preview)
    {
        feed.PreviewStatus = preview?.Status ?? LinkPreviewStatus.Unchecked;
        feed.PreviewTitle = preview?.Title;
        feed.PreviewImageUrl = preview?.ImageUrl;
        feed.FaviconUrl = preview?.FaviconUrl;
        feed.PreviewCheckedUtc = preview == null ? null : DateTime.UtcNow;
    }

    public async Task<bool> SetFeedHiddenAsync(Guid memberKey, int feedId, bool isHidden, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feed = await context.MemberFeeds
            .FirstOrDefaultAsync(f => f.Id == feedId && f.MemberProfile!.MemberKey == memberKey && !f.IsRemoved, ct);
        if (feed == null) return false;

        feed.IsHidden = isHidden;
        await context.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RemoveFeedAsync(Guid memberKey, int feedId, string? reason, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feed = await context.MemberFeeds
            .FirstOrDefaultAsync(f => f.Id == feedId && f.MemberProfile!.MemberKey == memberKey && !f.IsRemoved, ct);
        if (feed == null) return false;

        feed.IsRemoved = true;
        feed.RemovedReason = reason;
        feed.RemovedUtc = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return true;
    }

    public async Task MarkFeedPlatformSyncResultAsync(int feedId, bool succeeded, string? error, CancellationToken ct = default)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(ct);
        var feed = await context.MemberFeeds.FirstOrDefaultAsync(f => f.Id == feedId, ct);
        if (feed == null) return;

        feed.PlatformSyncStatus = succeeded ? FeedSyncStatus.Synced : FeedSyncStatus.Failed;
        feed.LastPlatformSyncAttemptUtc = DateTime.UtcNow;
        feed.LastPlatformSyncError = succeeded ? null : error;
        await context.SaveChangesAsync(ct);
    }
}

/// <summary>
/// What a deleted profile left outside the database: the uploaded avatar's media item, if any, the paths of the
/// pictures attached to activity the member added (see <see cref="ProfileActivityImageStore"/>) and the share ids of
/// the deleted season cards, whose share images may still be in the output cache.
/// </summary>
public sealed record DeletedProfileFiles(Guid? AvatarMediaKey, IReadOnlyList<string> ActivityImagePaths, IReadOnlyList<string> SeasonCardShareIds);

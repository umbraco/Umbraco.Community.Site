using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.ForumBadges;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Live profile source backed by <see cref="MemberProfileStore"/>. Replaces
/// <see cref="DummyProfileDataProvider"/> in DI. Only returns a profile for members who
/// have completed onboarding (see <see cref="OnboardingStatus.Completed"/>); an in-progress
/// onboarding is never visible. Profiles start hidden (see
/// <see cref="MemberProfileEntity.IsProfileVisible"/>) and a hidden profile is returned only
/// when the caller asks for it with <c>includeHidden</c>, which only the owner's own request does.
/// The links the member hid are never returned. While the member area is closed to the member (see
/// <see cref="MemberAreaAccess"/>: sign-in off and not in Early access) there is no profile at all, even for its owner,
/// so its page is the same 404 as a profile that was never set up.
/// </summary>
/// <remarks>
/// The community-activity collections (blog posts, videos, talks, forum posts,
/// packages, meetups) are always returned empty — populating those requires a real
/// external content-aggregation integration, which is out of scope for this provider.
/// Only <see cref="ProfileIdentity"/> (headline, bio, avatar, handle, feeds-as-social-links) and the
/// forum badges the member chose to show (<see cref="ForumBadgeService"/>, empty if the forum can't be reached) are real.
/// The display name, headline and bio are only ever the member's own text (copied from GitHub
/// once, at onboarding): an empty headline or bio is not shown, never replaced by the GitHub one.
/// </remarks>
public sealed class MemberProfileDataProvider : IProfileDataProvider
{
    private readonly MemberProfileStore _store;
    private readonly ProfileAvatarUrlResolver _avatarUrlResolver;
    private readonly FeedSubmissionImageProxyService _imageProxy;
    private readonly ForumBadgeService? _forumBadges;
    private readonly MemberAreaAccess? _memberAreaAccess;
    private readonly Blocking.IBlockedAccounts? _blockedAccounts;

    public MemberProfileDataProvider(
        MemberProfileStore store,
        ProfileAvatarUrlResolver avatarUrlResolver,
        FeedSubmissionImageProxyService imageProxy,
        ForumBadgeService? forumBadges = null,
        MemberAreaAccess? memberAreaAccess = null,
        Blocking.IBlockedAccounts? blockedAccounts = null)
    {
        _memberAreaAccess = memberAreaAccess;
        _blockedAccounts = blockedAccounts;
        _store = store;
        _avatarUrlResolver = avatarUrlResolver;
        _imageProxy = imageProxy;
        _forumBadges = forumBadges;
    }

    /// <summary>
    /// True when a visitor (not the owner) sees this profile: set up and shown. The rule <see cref="GetProfileAsync"/>
    /// applies without <c>includeHidden</c>, for callers that only need the answer, not the profile.
    /// </summary>
    public static bool IsShownToVisitors(MemberProfileEntity entity) =>
        entity.OnboardingStatus == OnboardingStatus.Completed && entity.IsProfileVisible;

    public async Task<CommunityProfile?> GetProfileAsync(string handle, bool includeHidden = false, CancellationToken cancellationToken = default)
    {
        var entity = await _store.GetByHandleAsync(handle, cancellationToken);
        if (entity == null
            || entity.OnboardingStatus != OnboardingStatus.Completed
            || (!IsShownToVisitors(entity) && !includeHidden)
            || (_memberAreaAccess != null && !await _memberAreaAccess.IsOpenForMemberAsync(entity.GitHubHandle))
            // A blocked account has no profile for anyone, its owner included (see Blocking.IBlockedAccounts).
            || (_blockedAccounts != null && await _blockedAccounts.IsBlockedMemberAsync(entity.MemberKey, entity.GitHubHandle, cancellationToken)))
        {
            return null;
        }

        var socialLinks = entity.Feeds
            .Where(f => !f.IsRemoved && !f.IsHidden)
            .OrderBy(f => f.SortOrder)
            .ThenBy(f => f.AddedUtc)
            .ThenBy(f => f.Id)
            .Select(f => new ProfileSocialLink(f.Platform, f.Url, _imageProxy.CreateProxyUrl(f.FaviconUrl)))
            .ToList();

        IReadOnlyList<ProfileBadge> badges = _forumBadges != null
            ? await _forumBadges.GetShownBadgesAsync(entity, cancellationToken)
            : [];

        return new CommunityProfile(
            Handle: entity.GitHubHandle,
            PlatformId: entity.PlatformProfileId,
            Identity: new ProfileIdentity(
                DisplayName: entity.EffectiveDisplayName,
                Headline: entity.Headline,
                Bio: entity.Bio,
                AvatarUrl: _avatarUrlResolver.Resolve(entity.AvatarMediaKey, entity.GitHubHandle),
                Location: null,
                Pronouns: null,
                IsMvp: false,
                MvpYears: [],
                GitHubHandle: entity.GitHubHandle,
                YouTubeChannelUrl: null,
                SocialLinks: socialLinks,
                HasCustomAvatar: entity.AvatarMediaKey.HasValue),
            BlogPosts: [],
            Videos: [],
            ForumPosts: [],
            Packages: [],
            Talks: [],
            Badges: badges,
            SocialPosts: [],
            Meetups: [])
        {
            DisplayChoices = ProfileDisplay.StoredChoices(entity),
            HighlightChoices = ProfileHighlights.StoredChoices(entity),
        };
    }
}

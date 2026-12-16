using UmbracoCommunity.Web.Features.Profiles.Slugs;

namespace UmbracoCommunity.Web.Features.Profiles.Data.Entities;

public enum OnboardingStatus
{
    NotStarted = 0,
    InProgress = 1,
    Completed = 2
}

/// <summary>
/// One row per community member who has started or completed onboarding. Keyed on the
/// stable Umbraco member <see cref="MemberKey"/> rather than the GitHub handle, since the
/// handle is only a denormalized cache synced from GitHub claims (see <see cref="GitHubHandle"/>).
/// </summary>
public class MemberProfileEntity
{
    public int Id { get; set; }

    /// <summary>The Umbraco member's stable <c>IMember.Key</c> — the durable identity.</summary>
    public Guid MemberKey { get; set; }

    /// <summary>
    /// Denormalized cache of the member's GitHub handle, synced when onboarding starts.
    /// Lets the profile content finder/provider resolve a profile by URL slug without a
    /// member-manager round trip. Not re-synced on every login.
    /// </summary>
    public string GitHubHandle { get; set; } = string.Empty;

    /// <summary>
    /// The last part of the member's public profile address. Starts as <see cref="GitHubHandle"/> and is the member's
    /// to change (rules in <see cref="ProfileSlug"/>, changed by <c>MemberProfileStore.ChangeSlugAsync</c>). Unique across members, compared case-insensitively.
    /// <see cref="GitHubHandle"/> stays the internal key: activity, matches, MVP years and badges never use the slug.
    /// </summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>
    /// True when the member's GitHub handle was already someone else's profile address when they joined, so
    /// <see cref="Slug"/> is a stand-in and the account page asks them to choose their own. Cleared once they do.
    /// </summary>
    public bool SlugNeedsChoosing { get; set; }

    /// <summary>
    /// Denormalized cache of the member's display name from GitHub, synced when onboarding starts.
    /// Only read when <see cref="DisplayNameOverride"/> is somehow empty, so the profile always has a name.
    /// </summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>
    /// The member's own display name: copied from GitHub at onboarding, then theirs to change. Never
    /// emptied by the member (the API refuses an empty name).
    /// </summary>
    public string? DisplayNameOverride { get; set; }

    /// <summary>
    /// The member's own headline: copied from their GitHub company at onboarding, then theirs to change.
    /// Null = no headline is shown. There is no fallback to <see cref="GitHubCompany"/>.
    /// </summary>
    public string? Headline { get; set; }

    /// <summary>
    /// The member's own bio: copied from their GitHub bio at onboarding, then theirs to change.
    /// Null = no bio is shown. There is no fallback to <see cref="GitHubBio"/>.
    /// </summary>
    public string? Bio { get; set; }

    /// <summary>
    /// The bio from the member's public GitHub profile, fetched once so onboarding can copy it into <see cref="Bio"/>.
    /// Never shown itself.
    /// </summary>
    public string? GitHubBio { get; set; }

    /// <summary>
    /// The company from the member's public GitHub profile, fetched alongside <see cref="GitHubBio"/> so onboarding can
    /// copy it into <see cref="Headline"/>. Never shown itself.
    /// </summary>
    public string? GitHubCompany { get; set; }

    /// <summary>When <see cref="GitHubBio"/> and <see cref="GitHubCompany"/> were fetched. Null = not fetched yet.</summary>
    public DateTime? GitHubFetchedUtc { get; set; }

    /// <summary>The display name to show: the member's own (always set after onboarding), else the GitHub name cached at sign-up.</summary>
    public string EffectiveDisplayName => ProfileText.Normalize(DisplayNameOverride) ?? DisplayName;

    /// <summary>Umbraco Media item key for an uploaded custom avatar. Null = use the GitHub avatar default.</summary>
    public Guid? AvatarMediaKey { get; set; }

    public OnboardingStatus OnboardingStatus { get; set; } = OnboardingStatus.NotStarted;

    public DateTime? OnboardingStartedUtc { get; set; }

    public DateTime? OnboardingCompletedUtc { get; set; }

    /// <summary>
    /// True once the member has chosen to show their profile. New profiles start hidden, so
    /// the public profile page renders for other visitors exactly as it does for a handle that
    /// has no profile, while the owner can still see and edit it.
    /// </summary>
    public bool IsProfileVisible { get; set; }

    /// <summary>
    /// Whether the member's profile is listed in the tenant's profile directory while it is shown. On by default; a member
    /// who wants a public profile but no listing switches it off on the account page. It only affects where people find
    /// the profile (the directory, the site search and the community activity feed): the profile itself and links to it are unchanged. A hidden profile is never listed, whatever this says.
    /// </summary>
    public bool IsListedInDirectory { get; set; } = true;

    /// <summary>
    /// True when the external content platform marks the member as a teammate (someone who works at Umbraco HQ), as
    /// <c>ProfileFeedJob</c> last read it. The Community activity block leaves teammates out; nothing else uses it.
    /// </summary>
    public bool IsTeammate { get; set; }

    /// <summary>The external platform's internal profile id, once it has a real claim endpoint. Null today.</summary>
    public string? PlatformProfileId { get; set; }

    /// <summary>
    /// The activity sections (see <see cref="Models.PlatformActivityGroups"/>) the member has switched
    /// off. Empty = every section is shown.
    /// </summary>
    public List<string> HiddenSections { get; set; } = [];

    /// <summary>The ids of single activities from the external content platform the member has hidden.</summary>
    public List<string> HiddenActivityIds { get; set; } = [];

    /// <summary>
    /// The sections (see <see cref="ProfileHighlights"/> for the keys) the member chose to make up their timeline's
    /// highlights. Null = the default highlights; empty = none of the sections, only <see cref="HighlightedActivityIds"/>.
    /// </summary>
    public List<string>? HighlightSections { get; set; }

    /// <summary>
    /// The ids of single activities the member added to their timeline's highlights, whatever their section. A hidden
    /// item stays hidden; an id that is no longer in the member's activity is ignored.
    /// </summary>
    public List<string> HighlightedActivityIds { get; set; } = [];

    /// <summary>
    /// The ids of the Umbraco forum badges the member chose to show on their profile (see
    /// <see cref="ForumBadges.ForumBadgeService"/>). Empty = none. A badge the member no longer holds is skipped when shown.
    /// </summary>
    public List<int> ShownForumBadgeIds { get; set; } = [];

    // Unused since the activity graph switch was removed; drop with the next migration.
    public bool HideActivityGraph { get; set; }

    // Unused since the preview cards switch was removed; drop with the next migration.
    public bool HideTimelineCards { get; set; }

    // Unused since the per-item "plain line" choice was removed; drop with the next migration.
    public List<string> NoCardActivityIds { get; set; } = [];

    /// <summary>
    /// When the member last agreed to the privacy policy: ticked the box and chose "Sign up with GitHub" on the onboarding
    /// page (see <c>PrivacyConsentLoginHandler</c>). Null for members who signed up before it was
    /// asked; they are never asked again.
    /// </summary>
    public DateTime? PrivacyPolicyAcceptedUtc { get; set; }

    /// <summary>
    /// The version of the privacy policy the member agreed to: the privacy policy page's last update (ISO 8601, UTC)
    /// at the time, or null when the tenant had no privacy policy page. Kept so members can be asked again when the
    /// policy changes, should we decide to.
    /// </summary>
    public string? PrivacyPolicyVersion { get; set; }

    /// <summary>
    /// True for a member who deleted their account and signed up again (their handle was still in
    /// <see cref="DeletedAccountEntity"/> when this profile was created): the external content platform is not asked
    /// about them (see <see cref="PausableProfileSyncClient"/>), so the old platform profile doesn't refill their new,
    /// empty account. Cleared once they add a link or activity themselves (see
    /// <see cref="MemberProfileStore.ResumePlatformLookupAsync"/>); from then on it is as for anyone else.
    /// </summary>
    public bool PlatformLookupPaused { get; set; }

    public DateTime CreatedUtc { get; set; }

    public DateTime UpdatedUtc { get; set; }

    public List<MemberFeedEntity> Feeds { get; set; } = [];

    public List<MemberPinnedItemEntity> PinnedItems { get; set; } = [];
}

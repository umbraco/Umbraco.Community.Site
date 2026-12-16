namespace UmbracoCommunity.Web.Features.Profiles.Models;

/// <summary>
/// A community member's public profile, aggregated from curated/external data.
/// Source-agnostic: the same shape is produced by the Phase 1 dummy provider and
/// the later platform-backed provider, so the view never changes between phases.
/// </summary>
/// <remarks>
/// <para><see cref="Handle"/> is the member's GitHub handle, the key activity, matches and MVP years are found by. The
/// profile's address can differ (see <c>MemberProfileEntity.Slug</c>); it is resolved to the handle before this is loaded.
/// <see cref="PlatformId"/> is the external platform's internal GUID, kept for linking back and
/// the later claim flow.</para>
/// <para>All collections are non-null (empty when absent) so the view can render
/// "nothing here yet" states without null checks.</para>
/// <para>Items that came from the external content platform carry its activity id
/// (<c>ActivityId</c>), which is what a member's hidden and pinned items refer to.</para>
/// </remarks>
public sealed record CommunityProfile(
    string Handle,
    string? PlatformId,
    ProfileIdentity Identity,
    IReadOnlyList<ProfileBlogPost> BlogPosts,
    IReadOnlyList<ProfileVideo> Videos,
    IReadOnlyList<ProfileForumPost> ForumPosts,
    IReadOnlyList<ProfilePackage> Packages,
    IReadOnlyList<ProfileTalk> Talks,
    IReadOnlyList<ProfileBadge> Badges,
    IReadOnlyList<ProfileSocialPost> SocialPosts,
    IReadOnlyList<ProfileMeetup> Meetups)
{
    /// <summary>What the member has chosen the activity sections show. Applied by <see cref="ProfileDisplay.Apply"/>.</summary>
    public ProfileDisplayChoices DisplayChoices { get; init; } = ProfileDisplayChoices.None;

    /// <summary>What the member has chosen their timeline's highlights are made of (see <see cref="ProfileHighlights"/>).</summary>
    public ProfileHighlightChoices HighlightChoices { get; init; } = ProfileHighlightChoices.Default;

    /// <summary>
    /// The member's forum counts over the last 12 months (topics, replies, accepted solutions) as the platform counts them,
    /// or null when the platform has none. Replies are only ever counted, never listed.
    /// </summary>
    public PlatformForumStats? ForumStats { get; init; }

    /// <summary>
    /// How many items each activity section had over the last 12 months, counted exactly (not from the few items shown),
    /// by section (see <see cref="PlatformActivityGroups"/>). A section with no key was not counted (the forum has its own
    /// <see cref="ForumStats"/>). Null when the platform has none.
    /// </summary>
    public IReadOnlyDictionary<string, int>? ActivityCounts { get; init; }

    /// <summary>
    /// Pairs of social posts (<c>ProfileTimeline.PairKey</c>) a model judged to be the same post shared on two
    /// platforms. Merged on the timeline.
    /// </summary>
    public IReadOnlySet<string> SamePosts { get; init; } = new HashSet<string>();

    /// <summary>
    /// Set while the timeline is still being built: some social posts are still being checked for copies of each other.
    /// The page then shows a progress bar instead of the activity graph and timeline. Null when done.
    /// </summary>
    public ProfileJudgingProgress? JudgingProgress { get; init; }

    /// <summary>Pull requests the member got merged into Umbraco repositories on GitHub, newest first.</summary>
    public IReadOnlyList<ProfileGitHubItem> PullRequests { get; init; } = [];

    /// <summary>Issues the member opened on Umbraco repositories on GitHub, newest first.</summary>
    public IReadOnlyList<ProfileGitHubItem> Issues { get; init; } = [];

    /// <summary>The events Umbraco organises that the member attended (Codegardens and others), newest first, one per event.</summary>
    public IReadOnlyList<ProfileEventAttendance> EventsAttended { get; init; } = [];

    /// <summary>The talks the member gave at events Umbraco organises (from the events' Sessionize programmes), newest first.</summary>
    public IReadOnlyList<ProfileEventTalk> EventTalks { get; init; } = [];

    /// <summary>
    /// The uProfile articles on umbraco.com that feature the member, newest first. Shown in the Blog posts section, but
    /// never counted as the member's own blog posts.
    /// </summary>
    public IReadOnlyList<ProfileUProfile> UProfiles { get; init; } = [];

    /// <summary>
    /// True when the external content platform marks the member as a teammate (someone who works at Umbraco HQ). Only
    /// set by <c>ProfileActivityService.EnrichAsync</c> when the platform's activity loaded.
    /// </summary>
    public bool IsTeammate { get; init; }

    /// <summary>Activity the member added by hand that has no section of its own (a talk, a contribution, a podcast, anything else).</summary>
    public IReadOnlyList<ProfileOtherActivity> OtherActivities { get; init; } = [];

    /// <summary>
    /// The pictures the member attached to activity they added by hand, by activity id, at their address on this site
    /// (see <see cref="ProfileActivityImageStore"/>). Shown on the item's timeline card instead of whatever its page offers.
    /// </summary>
    public IReadOnlyDictionary<string, string> ActivityImages { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The platform groups whose activity the profile may not hold all of (the platform gave as many items as asked for),
    /// so they may have older items. The timeline adds those from the cached full history (see <see cref="ProfileHistory"/>).
    /// </summary>
    public IReadOnlySet<string> PartialGroups { get; init; } = new HashSet<string>();

    /// <summary>
    /// The member's pinned activities, in their order. Empty until <see cref="ProfileDisplay.Apply"/> has run,
    /// and when nothing pinned can be shown.
    /// </summary>
    public IReadOnlyList<ProfileFeaturedItem> FeaturedItems { get; init; } = [];
}

/// <summary>Core identity and "about" details shown in the profile header.</summary>
/// <remarks><see cref="AvatarUrl"/> is resolved by the provider from
/// <see cref="GitHubHandle"/> (<c>https://github.com/{handle}.png</c>), falling back
/// to a platform-supplied value, then to a default placeholder in the view.</remarks>
public sealed record ProfileIdentity(
    string DisplayName,
    string? Headline,
    string? Bio,
    string? AvatarUrl,
    string? Location,
    string? Pronouns,
    bool IsMvp,
    IReadOnlyList<int> MvpYears,
    string? GitHubHandle,
    string? YouTubeChannelUrl,
    IReadOnlyList<ProfileSocialLink> SocialLinks,
    bool HasCustomAvatar)
{
    /// <summary>True when the newest of <see cref="MvpYears"/> is the current MVP year. Set by <see cref="ProfileMvp"/>.</summary>
    public bool IsCurrentMvp { get; init; }
}

/// <summary>A blog post or article the member has written, from any source.</summary>
public sealed record ProfileBlogPost(
    string Title,
    string Url,
    DateTimeOffset PublishedAt,
    string? Source,
    string? Excerpt = null,
    string? ActivityId = null);

/// <summary>A YouTube video. May be sourced from the external platform or derived from the channel link.</summary>
/// <param name="ThumbnailUrl">
/// The thumbnail's address on its own site. Never put in front of a visitor as it is: the timeline shows a copy
/// stored by <see cref="ProfileTimelineImageStore"/>.
/// </param>
public sealed record ProfileVideo(
    string Title,
    string Url,
    string? ThumbnailUrl,
    DateTimeOffset? PublishedAt,
    string? Description = null,
    string? ActivityId = null);

/// <summary>A topic the member started on the Umbraco community forum, or an answer of theirs that was accepted as the solution (<paramref name="IsSolution"/>).</summary>
public sealed record ProfileForumPost(
    string Title,
    string Url,
    DateTimeOffset PostedAt,
    int? Replies,
    string? ActivityId = null,
    bool IsSolution = false);

/// <summary>A released package and its published versions (newest first).</summary>
/// <param name="IsNew">True when this is the package's first release ever (its first version), not a routine one.</param>
/// <param name="IsMajor">True when this release is a major version (e.g. 4.x to 5.0.0, see <see cref="PackageReleases.IsMajorRelease"/>).</param>
/// <param name="Date">When the package was last active (its latest release, or the date the member gave). Null when not known.</param>
public sealed record ProfilePackage(
    string Name,
    string Url,
    IReadOnlyList<string> Versions,
    string? Description = null,
    string? ActivityId = null,
    DateTimeOffset? Date = null,
    bool IsNew = false,
    bool IsMajor = false);

/// <summary>A talk given by the member, sourced from Sessionize.</summary>
public sealed record ProfileTalk(
    string Title,
    string? EventName,
    DateTimeOffset? Date,
    string? Url,
    string? Description = null);

/// <summary>A badge earned by the member (e.g. from the forum profile).</summary>
/// <param name="IconUrl">The badge's picture on this site (e.g. through the image proxy), or null to show the generic badge icon.</param>
/// <param name="BadgeType">"Gold", "Silver" or "Bronze" for a forum badge, or null.</param>
/// <param name="Url">The badge's page (for a forum badge, built by <c>ForumProfileUrl.BadgeUrl</c>), or null for no link.</param>
public sealed record ProfileBadge(
    string Name,
    string? IconUrl,
    string? Description,
    DateTimeOffset? AwardedAt,
    string? BadgeType = null,
    string? Url = null);

/// <summary>A link to the member's presence on an external platform.</summary>
public sealed record ProfileSocialLink(
    string Platform,
    string Url,
    string? FaviconUrl = null);

/// <summary>A post the member made on a social platform (LinkedIn, Mastodon, Bluesky).</summary>
public sealed record ProfileSocialPost(
    string Platform,
    string Url,
    string Text,
    DateTimeOffset PostedAt,
    string? ActivityId = null);

/// <summary>
/// A meet-up activity. Reads as a sentence, e.g.
/// "{Action} {EventName}, {Group}, {date}" → "RSVP'd yes to UmbLeeds: Codegarden review,
/// Umbraco Leeds Meetup group, 18th June 2026".
/// </summary>
public sealed record ProfileMeetup(
    string Action,
    string EventName,
    string? Group,
    DateTimeOffset Date,
    string? Url = null,
    string? ActivityId = null)
{
    /// <summary>True when the member spoke at the event (the <see cref="Action"/> then says so).</summary>
    public bool Spoke { get; init; }

    /// <summary>True when the member hosted the event, even when <see cref="Action"/> says they spoke at it.</summary>
    public bool Hosted { get; init; }

    /// <summary>
    /// The member's own description of the event, for an event they added by hand; null for meet-ups from the
    /// platform. When set, it is shown on the timeline card instead of the page's own description.
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>A pull request or issue on GitHub.</summary>
/// <param name="Repository">The repository as <c>owner/name</c>, e.g. <c>umbraco/Umbraco-CMS</c>; null when the address doesn't say.</param>
public sealed record ProfileGitHubItem(
    string Title,
    string Url,
    string? Repository,
    DateTimeOffset Date,
    string? ActivityId = null);

/// <summary>
/// An event Umbraco organises that the member attended (a Codegarden, Umbraco DK Festival…). Shown as "Attended
/// {EventName}" with <paramref name="Attendance"/> as its meta line. It has no page of its own to link to.
/// </summary>
/// <param name="EventName">The event, e.g. "Codegarden 2025" or "Umbraco DK Festival".</param>
/// <param name="Attendance">How they took part: "In person" or "Online"; null when the platform doesn't say.</param>
/// <param name="Date">The event's first day.</param>
public sealed record ProfileEventAttendance(
    string EventName,
    string? Attendance,
    DateTimeOffset Date,
    string? ActivityId = null)
{
    /// <summary>What the timeline and Featured block show, e.g. "Attended Codegarden 2025".</summary>
    public string Title => $"Attended {EventName}";

    /// <summary>True for a Codegarden, which keeps its own icon and label; false for every other event.</summary>
    public bool IsCodegarden { get; init; }
}

/// <summary>
/// A uProfile article (Umbraco's community member spotlight on umbraco.com) that features the member. It is in the Blog
/// posts section with an icon and label of its own, but it is about the member, not by them, so it is never counted as
/// one of their blog posts.
/// </summary>
/// <param name="ActivityId">Made from the address (see <see cref="ActivityIdFor"/>): the platform sends no id for it.</param>
public sealed record ProfileUProfile(
    string Title,
    string Url,
    DateTimeOffset Date,
    string ActivityId)
{
    /// <summary>What the timeline, the Featured block and the activity feed say about it.</summary>
    public const string Meta = "Featured in uProfile";

    /// <summary>The icon it is drawn with (see <c>_KindIcon.cshtml</c>).</summary>
    public const string IconKey = "uprofile";

    private const string ActivityIdPrefix = "uprofile:";

    /// <summary>
    /// A stable id for the article at <paramref name="url"/>, so it can be hidden and pinned like any other item: the
    /// prefix and a hash of the address (ignoring case and a trailing slash).
    /// </summary>
    public static string ActivityIdFor(string url)
    {
        var normalised = url.Trim().TrimEnd('/').ToLowerInvariant();
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(normalised));
        return ActivityIdPrefix + Convert.ToHexString(hash, 0, 8).ToLowerInvariant();
    }

    /// <summary>True for the activity id of a uProfile (see <see cref="ActivityIdFor"/>).</summary>
    public static bool IsActivityId(string? activityId) =>
        activityId != null && activityId.StartsWith(ActivityIdPrefix, StringComparison.Ordinal);
}

/// <summary>
/// A talk the member gave at an event Umbraco organises, imported from the event's Sessionize programme. Shown in the
/// Events section with the session title as its title and <paramref name="SpokeAt"/> as its meta line. It has no page of
/// its own to link to. Not the older <see cref="ProfileTalk"/>, which only dummy data uses.
/// </summary>
/// <param name="Title">The session title.</param>
/// <param name="SpokeAt">"Spoke at {event}", e.g. "Spoke at Umbraco DK Festival 2026"; null when the platform doesn't say.</param>
/// <param name="Date">The event day.</param>
public sealed record ProfileEventTalk(
    string Title,
    string? SpokeAt,
    DateTimeOffset Date,
    string? ActivityId = null);

/// <summary>A piece of activity the member added by hand; <paramref name="Kind"/> says what it is (e.g. "Talk").</summary>
public sealed record ProfileOtherActivity(
    string Kind,
    string Title,
    string Url,
    DateTimeOffset Date,
    string? Description = null,
    string? ActivityId = null)
{
    /// <summary>True when it is a talk the member gave (added as the "Talk" kind).</summary>
    public bool IsTalk { get; init; }
}

/// <summary>How far the check of social posts for copies has got: <paramref name="Done"/> of <paramref name="Total"/> pairs.</summary>
public sealed record ProfileJudgingProgress(int Done, int Total)
{
    /// <summary>Whole percent done, 0 to 99 (100 only once nothing is left).</summary>
    public int Percent => Total <= 0 ? 0 : Math.Min(99, (int)(100L * Done / Total));
}

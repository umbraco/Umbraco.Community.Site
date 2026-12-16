using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// What the model is told about a member: only what their public profile shows an anonymous visitor (see
/// <see cref="ISeasonCardProfileSource"/>), cut to a compact size. Never an email address, member key or anything the
/// member hid.
/// </summary>
/// <param name="DisplayName">The name on the profile.</param>
/// <param name="Headline">The profile's headline, if any.</param>
/// <param name="Bio">The profile's bio, if any.</param>
/// <param name="MvpYears">The MVP years the profile shows, newest first.</param>
/// <param name="Pinned">The items the member pinned to the top of their profile: kind and title, with their note.</param>
/// <param name="RecentActivity">
/// A sample of the timeline: the newest few entries of each section (see <see cref="PerSection"/>), so pull requests,
/// issues and events reach the model alongside the busier sections, with the repository of a pull request or issue
/// and the member's role at an event. Kind and title, never a link. With a <see cref="SeasonYear"/>, only entries
/// dated in that year or later: what the card is about.
/// </param>
/// <remarks>
/// <see cref="ExistingAnimals"/> and <see cref="AnimalGroup"/> are not profile data: the animals of the cards the member
/// already has this season, so the model picks a different one, and the group of animals suggested for this card.
/// </remarks>
public sealed record SeasonCardPromptInput(
    string DisplayName,
    string? Headline,
    string? Bio,
    IReadOnlyList<int> MvpYears,
    IReadOnlyList<string> Pinned,
    IReadOnlyList<string> RecentActivity)
{
    public const int MaxNameLength = 80;
    public const int MaxHeadlineLength = 160;
    public const int MaxBioLength = 600;
    public const int MaxTitleLength = 120;
    public const int MaxPinned = ProfileDisplay.MaxPinnedItems;
    public const int MaxRecentActivity = 32;

    /// <summary>The longest repository name shown with a pull request or issue.</summary>
    public const int MaxRepositoryLength = 60;

    /// <summary>The ways the member took part, as phrases without any numbers (see <see cref="Involvement"/>).</summary>
    public IReadOnlyList<string> Involvement { get; init; } = [];

    /// <summary>
    /// The year being wrapped, when the input was built for one: <see cref="RecentActivity"/> then only holds activity
    /// from that year on, and older activity is at most a little background in <see cref="EarlierActivity"/>.
    /// </summary>
    public int? SeasonYear { get; init; }

    /// <summary>
    /// A few items from before <see cref="SeasonYear"/>, only when that year shows little (fewer than
    /// <see cref="EarlierActivityBelow"/> items), so a quiet year still has some context; never what the card is about.
    /// </summary>
    public IReadOnlyList<string> EarlierActivity { get; init; } = [];

    /// <summary>Below this many items from the season year, a few earlier ones are added as background.</summary>
    public const int EarlierActivityBelow = 6;

    /// <summary>The most earlier items added as background.</summary>
    public const int MaxEarlierActivity = 5;

    /// <summary>The animals on the member's earlier cards this season, oldest first. Empty for their first card.</summary>
    public IReadOnlyList<string> ExistingAnimals { get; init; } = [];

    /// <summary>The group of animals the model is asked to look in first (see <see cref="SeasonCardAnimalGroups"/>), if any.</summary>
    public string? AnimalGroup { get; init; }

    /// <summary>How many of each section's newest entries go in the sample; a section not listed gets <see cref="DefaultPerSection"/>.</summary>
    public static readonly IReadOnlyDictionary<string, int> PerSection = new Dictionary<string, int>
    {
        [PlatformActivityGroups.Meetups] = 6,
        [PlatformActivityGroups.PullRequests] = 5,
        [PlatformActivityGroups.Issues] = 4,
        [PlatformActivityGroups.Social] = 3,
    };

    public const int DefaultPerSection = 4;

    /// <summary>
    /// Builds the input from a profile as a visitor sees it and the timeline entries the profile page shows for it.
    /// <paramref name="activityCounts"/> are the profile's 12-month counts (with switched-off sections already left
    /// out); only whether each is above 0 is used, for <see cref="Involvement"/>, never the number itself.
    /// With <paramref name="seasonYear"/>, the activity and involvement only come from entries dated in that year or
    /// later (the counts already cover just the last 12 months); a quiet year gets a few earlier items as background.
    /// </summary>
    public static SeasonCardPromptInput From(
        CommunityProfile profile,
        IReadOnlyList<ProfileTimelineEntry> timeline,
        IReadOnlyDictionary<string, int>? activityCounts = null,
        int? seasonYear = null)
    {
        var current = seasonYear is { } year ? timeline.Where(e => e.Date.UtcDateTime.Year >= year).ToList() : timeline;
        var recent = Sample(current);
        var earlier = seasonYear is { } y && recent.Count < EarlierActivityBelow
            ? Sample(timeline.Where(e => e.Date.UtcDateTime.Year < y).ToList()).Take(MaxEarlierActivity).ToList()
            : [];

        var identity = profile.Identity;
        return new SeasonCardPromptInput(
            Cut(identity.DisplayName, MaxNameLength) ?? profile.Handle,
            Cut(identity.Headline, MaxHeadlineLength),
            Cut(identity.Bio, MaxBioLength),
            identity.MvpYears.OrderByDescending(y => y).Take(10).ToList(),
            profile.FeaturedItems
                .Take(MaxPinned)
                .Select(i => Line(i.Group, i.Title, ProfileUProfile.IsActivityId(i.ActivityId)) + (Cut(i.Reason, MaxTitleLength) is { } reason ? $" (their note: {reason})" : string.Empty))
                .ToList(),
            recent)
        {
            Involvement = InvolvementOf(current, activityCounts, profile.ForumStats),
            SeasonYear = seasonYear,
            EarlierActivity = earlier,
        };
    }

    // The newest few of each section, in the profile page's section order: events where the member spoke or hosted
    // first, and each package once (a release is an entry of its own).
    private static IReadOnlyList<string> Sample(IReadOnlyList<ProfileTimelineEntry> timeline) =>
        PlatformActivityGroups.All
            .SelectMany(group => timeline
                .Where(e => e.Group == group)
                .OrderByDescending(e => e.IsTalk || e.IsHosting)
                .ThenByDescending(e => e.Date)
                .DistinctBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
                .Take(PerSection.GetValueOrDefault(group, DefaultPerSection)))
            .Take(MaxRecentActivity)
            .Select(Line)
            .ToList();

    private static string Line(string group, string title, bool isUProfile = false) =>
        $"{(isUProfile ? UProfileLabel : ProfileDisplay.SectionLabel(group))}: {Cut(title, MaxTitleLength) ?? "(untitled)"}";

    // A uProfile is in the Blog posts section, but it is an article about the member, not one they wrote.
    private const string UProfileLabel = "Featured in uProfile (Umbraco's community spotlight, written about them)";

    private static string Line(ProfileTimelineEntry entry)
    {
        var context = entry.Group switch
        {
            PlatformActivityGroups.Meetups => entry switch
            {
                // A talk at one of Umbraco's events is titled after the session, so say where it was given.
                { IsEventTalk: true } => entry.Meta is { Length: > 0 } spokeAt
                    ? $"a talk they gave; {Cut(spokeAt, MaxRepositoryLength)}"
                    : "a talk they gave",
                { IsTalk: true, IsHosting: true } => "spoke at and hosted",
                { IsTalk: true } => "spoke at",
                { IsHosting: true } => "hosted",
                _ => null,
            },
            PlatformActivityGroups.Other when entry.IsTalk => "a talk they gave",
            PlatformActivityGroups.PullRequests or PlatformActivityGroups.Issues => Cut(entry.Meta, MaxRepositoryLength),
            _ => null,
        };
        if (entry.IsUProfile)
        {
            return Line(entry.Group, entry.Title, isUProfile: true);
        }

        var label = ProfileDisplay.SectionLabel(entry.Group);
        return $"{(context == null ? label : $"{label} ({context})")}: {Cut(entry.Title, MaxTitleLength) ?? "(untitled)"}";
    }

    // The kinds of things the member did, as plain phrases: whether there was any, never how many, so the model can
    // pick up the shape of their year (reviewing, speaking, hosting) even for activity that is only ever counted.
    private static IReadOnlyList<string> InvolvementOf(
        IReadOnlyList<ProfileTimelineEntry> timeline, IReadOnlyDictionary<string, int>? counts, PlatformForumStats? forum)
    {
        bool Any(string key) => counts?.GetValueOrDefault(key) > 0;
        bool Listed(string group) => timeline.Any(e => e.Group == group && !e.IsUProfile);

        var phrases = new List<(bool Done, string Phrase)>
        {
            (Listed(PlatformActivityGroups.Blog), "wrote blog posts"),
            (Listed(PlatformActivityGroups.Videos), "made videos"),
            (Listed(PlatformActivityGroups.Packages), "released packages"),
            (timeline.Any(e => e.Group == PlatformActivityGroups.Forum && !e.IsSolution), "started forum topics"),
            (forum?.Replies > 0, "replied to forum topics"),
            (timeline.Any(e => e.IsSolution) || Any(ProfileActivityGraph.SolvedKey), "had forum answers marked as the solution"),
            (Listed(PlatformActivityGroups.PullRequests) || Any(PlatformActivityGroups.PullRequests), "got pull requests merged into Umbraco projects"),
            (Any(ProfileActivityGraph.ReviewsKey), "reviewed pull requests"),
            (Listed(PlatformActivityGroups.Issues) || Any(PlatformActivityGroups.Issues), "opened issues on Umbraco projects"),
            (Any(ProfileActivityGraph.IssueCommentsKey), "commented on issues"),
            (timeline.Any(e => e.IsTalk), "gave talks"),
            (timeline.Any(e => e.IsHosting), "hosted events"),
            (timeline.Any(e => e.Group == PlatformActivityGroups.Meetups && !e.IsTalk && !e.IsHosting), "signed up for community events"),
            (Listed(PlatformActivityGroups.Social), "shared posts on social media"),
            (timeline.Any(e => e.IsUProfile), "were featured in Umbraco's uProfile community spotlight"),
        };
        return phrases.Where(p => p.Done).Select(p => p.Phrase).ToList();
    }

    private static string? Cut(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length > max ? text[..max].TrimEnd() + "…" : text;
    }
}

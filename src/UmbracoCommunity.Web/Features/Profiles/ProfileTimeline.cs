using System.Globalization;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Builds the profile's timeline: every dated item in the activity sections (blog posts, videos, packages, GitHub
/// pull requests and issues, events (meet-ups and Codegardens attended), forum and social posts, and activity added by
/// hand), newest first and grouped by month. Talks are not an activity section and stay out of it. A package with no known date is left out, since it can't be
/// placed. Expects a profile that <see cref="ProfileDisplay.Apply"/> has already run on, so hidden sections and
/// items are already gone.
/// </summary>
public static class ProfileTimeline
{
    /// <summary>The query string parameter that selects the type filter, e.g. <c>?type=blog</c>.</summary>
    public const string TypeQueryKey = "type";

    /// <summary>The query string parameter that selects the timeline's page, e.g. <c>?page=2</c>.</summary>
    public const string PageQueryKey = "page";

    /// <summary>How many entries a page of the timeline holds.</summary>
    public const int PageSize = 30;

    /// <summary>
    /// One page of the timeline: the entries that match the type filter (see <see cref="IsShown"/>), newest first, cut into
    /// pages of <see cref="PageSize"/>. <paramref name="requestedPage"/> is the raw <c>?page=</c> value; anything that isn't
    /// a page number, or is past the end, gives the nearest real page (so a bad address shows the first or last page).
    /// </summary>
    public static ProfileTimelinePage Paginate(
        IReadOnlyList<ProfileTimelineEntry> entries,
        string? selectedType,
        bool hasTypeFilter,
        string? requestedPage,
        ProfileHighlightChoices? highlights = null)
    {
        var matching = entries.Where(e => IsShown(e, selectedType, hasTypeFilter, highlights)).ToList();
        var pageCount = Math.Max(1, (matching.Count + PageSize - 1) / PageSize);
        var page = int.TryParse(requestedPage, out var number) ? Math.Clamp(number, 1, pageCount) : 1;
        return new ProfileTimelinePage(matching.Skip((page - 1) * PageSize).Take(PageSize).ToList(), page, pageCount, matching.Count);
    }

    /// <summary>
    /// The short line a package release shows: "New package" for its first release, "v5.0.0, major release" for a major
    /// one (its version from its NuGet address), otherwise its newest listed version when there is one.
    /// </summary>
    public static string? ReleaseMeta(ProfilePackage package)
    {
        if (package.IsNew)
        {
            return "New package";
        }

        if (package.IsMajor)
        {
            return PackageReleases.VersionOf(package.Url) is { } version ? $"v{version}, major release" : "Major release";
        }

        return package.Versions.Count > 0 ? "v" + package.Versions[0] : null;
    }

    /// <summary>A month heading with a three-letter month name, e.g. "Mar 2026".</summary>
    public static string MonthLabel(int year, int month) =>
        new DateTime(year, month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>The icon (see <c>_KindIcon.cshtml</c>) for an activity section.</summary>
    public static string IconKey(string group) => group switch
    {
        PlatformActivityGroups.Blog => "blog",
        PlatformActivityGroups.Videos => "video",
        PlatformActivityGroups.Packages => "package",
        PlatformActivityGroups.Meetups => "meetup",
        PlatformActivityGroups.Forum => "forum",
        PlatformActivityGroups.Social => "social",
        PlatformActivityGroups.PullRequests => "pullrequest",
        PlatformActivityGroups.Issues => "issue",
        _ => "other",
    };

    /// <summary>Every dated item in the profile's activity sections, newest first.</summary>
    public static IReadOnlyList<ProfileTimelineEntry> Entries(CommunityProfile profile)
    {
        var entries = new List<ProfileTimelineEntry>();

        entries.AddRange(profile.BlogPosts.Select(p => new ProfileTimelineEntry(
            PlatformActivityGroups.Blog, p.ActivityId, p.Title, p.Url, p.Excerpt, p.PublishedAt, p.Source, null)));

        // A uProfile featuring the member is an article on umbraco.com, in the Blog posts section with an icon and meta
        // line of its own, so it doesn't read as a post they wrote (see ProfileTimelineEntry.IsUProfile).
        entries.AddRange(profile.UProfiles.Select(u => new ProfileTimelineEntry(
            PlatformActivityGroups.Blog, u.ActivityId, u.Title, u.Url, null, u.Date, ProfileUProfile.Meta, null)));

        entries.AddRange(profile.Videos
            .Where(v => v.PublishedAt != null)
            .Select(v => new ProfileTimelineEntry(
                PlatformActivityGroups.Videos, v.ActivityId, v.Title, v.Url, v.Description, v.PublishedAt!.Value, null, v.ThumbnailUrl)));

        entries.AddRange(profile.Packages
            .Where(p => p.Date != null)
            .Select(p => new ProfileTimelineEntry(
                PlatformActivityGroups.Packages,
                p.ActivityId,
                p.Name,
                p.Url,
                p.Description,
                p.Date!.Value,
                ReleaseMeta(p),
                null)
            {
                IsNewPackage = p.IsNew,
                IsMajorRelease = p.IsMajor && !p.IsNew,
            }));

        entries.AddRange(profile.PullRequests.Select(p => new ProfileTimelineEntry(
            PlatformActivityGroups.PullRequests, p.ActivityId, p.Title, p.Url, null, p.Date, p.Repository, null)));

        entries.AddRange(profile.Issues.Select(i => new ProfileTimelineEntry(
            PlatformActivityGroups.Issues, i.ActivityId, i.Title, i.Url, null, i.Date, i.Repository, null)));

        entries.AddRange(profile.Meetups.Select(m => new ProfileTimelineEntry(
            PlatformActivityGroups.Meetups,
            m.ActivityId,
            m.EventName,
            m.Url,
            m.Description,
            m.Date,
            string.IsNullOrEmpty(m.Group) ? m.Action : $"{m.Action} · {m.Group}",
            null)
        {
            IsTalk = m.Spoke,
            IsHosting = m.Hosted,
        }));

        // An event attended is in the Events section with the meet-ups: a Codegarden with a ticket for its icon, any other
        // event with a calendar. No link: it has no page of the member's own, so it is drawn as a plain card.
        entries.AddRange(profile.EventsAttended.Select(c => new ProfileTimelineEntry(
            PlatformActivityGroups.Meetups, c.ActivityId, c.Title, null, null, c.Date, c.Attendance, null)
        {
            IsEventAttended = true,
            IsCodegarden = c.IsCodegarden,
        }));

        // A talk at one of Umbraco's events is in the Events section too, beside the meet-up talks: the session title,
        // with where it was given as its meta line. No link, like a Codegarden attended.
        entries.AddRange(profile.EventTalks.Select(t => new ProfileTimelineEntry(
            PlatformActivityGroups.Meetups, t.ActivityId, t.Title, null, null, t.Date, t.SpokeAt, null)
        {
            IsTalk = true,
            IsEventTalk = true,
        }));

        entries.AddRange(profile.ForumPosts.Select(p => new ProfileTimelineEntry(
            PlatformActivityGroups.Forum,
            p.ActivityId,
            p.Title,
            p.Url,
            null,
            p.PostedAt,
            p.IsSolution ? "Solved" : p.Replies is { } replies ? $"{replies} replies" : null,
            null)
        {
            IsSolution = p.IsSolution,
        }));

        entries.AddRange(MergeCrossPosts(profile.SocialPosts.Select(p => new ProfileTimelineEntry(
            PlatformActivityGroups.Social, p.ActivityId, p.Text, p.Url, null, p.PostedAt, p.Platform, null)), profile.SamePosts));

        entries.AddRange(profile.OtherActivities.Select(a => new ProfileTimelineEntry(
            PlatformActivityGroups.Other, a.ActivityId, a.Title, a.Url, a.Description, a.Date, a.Kind, null)
        {
            IsTalk = a.IsTalk,
        }));

        // Stable order for items on the same date: the order of the sections above.
        return entries
            .Select((entry, index) => (entry, index))
            .OrderByDescending(e => e.entry.Date)
            .ThenBy(e => e.index)
            .Select(e => WithOwnImage(e.entry, profile.ActivityImages))
            .ToList();
    }

    /// <summary>The entry with the picture the member attached to it (see <see cref="CommunityProfile.ActivityImages"/>), if any.</summary>
    private static ProfileTimelineEntry WithOwnImage(ProfileTimelineEntry entry, IReadOnlyDictionary<string, string> images) =>
        entry.ActivityId != null && images.TryGetValue(entry.ActivityId, out var image)
            ? entry with { OwnImageUrl = image }
            : entry;

    /// <summary>How far apart two posts can be and still be the same post shared twice.</summary>
    internal static readonly TimeSpan CrossPostWindow = TimeSpan.FromHours(6);

    /// <summary>
    /// Folds a post that was shared more than once (on Mastodon and Bluesky, or twice on one platform) into one entry. Which posts are
    /// the same post is decided by a model (see <see cref="ICrossPostJudge"/>); <paramref name="confirmedSamePosts"/> holds
    /// the pairs it confirmed (see <see cref="PairKey"/>). A post joins a group when it is the same post as any member, so
    /// four copies join up even when the newest and the oldest don't match each other directly. The newest stays (its id, so
    /// hide and pin choices keep matching), linking to its own post, except that a LinkedIn post with a copy elsewhere links to
    /// the newest such copy instead, as LinkedIn often asks visitors to sign in. Its meta lists the platforms
    /// ("bluesky, mastodon"). A copy on the same platform (posted twice) is merged too.
    /// </summary>
    internal static IReadOnlyList<ProfileTimelineEntry> MergeCrossPosts(
        IEnumerable<ProfileTimelineEntry> posts,
        IReadOnlySet<string>? confirmedSamePosts = null)
    {
        var groups = new List<(ProfileTimelineEntry Lead, List<ProfileTimelineEntry> Members)>();
        foreach (var post in posts.OrderByDescending(p => p.Date))
        {
            var match = confirmedSamePosts is { Count: > 0 }
                ? groups.FindIndex(g => g.Members.Any(m => confirmedSamePosts.Contains(PairKey(m.ActivityId, post.ActivityId))))
                : -1;

            if (match < 0)
            {
                groups.Add((post, [post]));
            }
            else
            {
                groups[match].Members.Add(post);
            }
        }

        return groups
            .Select(g => g.Members.Count == 1
                ? g.Lead
                : g.Lead with
                {
                    Url = IsLinkedIn(g.Lead) && g.Members.FirstOrDefault(m => !IsLinkedIn(m) && !string.IsNullOrEmpty(m.Url)) is { } open
                        ? open.Url
                        : g.Lead.Url,
                    Meta = string.Join(", ", g.Members
                        .Select(m => m.Meta ?? string.Empty)
                        .Where(p => p.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .Order(StringComparer.OrdinalIgnoreCase)),
                })
            .ToList();
    }

    private static bool IsLinkedIn(ProfileTimelineEntry post) =>
        string.Equals(post.Meta?.Trim(), "linkedin", StringComparison.OrdinalIgnoreCase);

    /// <summary>An order-independent key for two posts' activity ids, or an empty string when either has none.</summary>
    internal static string PairKey(string? idA, string? idB) =>
        string.IsNullOrEmpty(idA) || string.IsNullOrEmpty(idB)
            ? string.Empty
            : string.CompareOrdinal(idA, idB) <= 0 ? $"{idA}|{idB}" : $"{idB}|{idA}";

    /// <summary>
    /// Pairs of posts that could be the same post shared twice: at most
    /// <see cref="CrossPostWindow"/> apart, on any platforms, the closest in time first. Whether they are the same is for the model to say.
    /// </summary>
    internal static IReadOnlyList<(ProfileTimelineEntry A, ProfileTimelineEntry B)> CandidatePairs(IEnumerable<ProfileTimelineEntry> posts)
    {
        var items = posts
            .Where(p => !string.IsNullOrEmpty(p.ActivityId) && !string.IsNullOrWhiteSpace(p.Title))
            .DistinctBy(p => p.ActivityId)
            .OrderByDescending(p => p.Date)
            .ToList();

        var pairs = new List<(ProfileTimelineEntry, ProfileTimelineEntry)>();
        for (var i = 0; i < items.Count; i++)
        {
            for (var j = i + 1; j < items.Count; j++)
            {
                // Newest first: every later item is older still, so none further along is close enough either.
                if (items[i].Date - items[j].Date > CrossPostWindow)
                {
                    break;
                }

                pairs.Add((items[i], items[j]));
            }
        }

        // Closest in time first: a post shared twice goes out within minutes or hours, so these are the likeliest
        // matches and the ones to ask about first when only some pairs can be.
        return pairs.OrderBy(p => (p.Item1.Date - p.Item2.Date).Duration()).ToList();
    }

    /// <summary>The entries grouped by calendar month (UTC), newest month first, keeping their order within a month.</summary>
    public static IReadOnlyList<ProfileTimelineMonth> ByMonth(IEnumerable<ProfileTimelineEntry> entries) =>
        entries
            .GroupBy(e => (e.Date.UtcDateTime.Year, e.Date.UtcDateTime.Month))
            .OrderByDescending(g => g.Key.Year)
            .ThenByDescending(g => g.Key.Month)
            .Select(g => new ProfileTimelineMonth(
                MonthLabel(g.Key.Year, g.Key.Month),
                $"{g.Key.Year:D4}-{g.Key.Month:D2}",
                g.ToList()))
            .ToList();

    /// <summary>
    /// The type the timeline is filtered by: <paramref name="requested"/> (ignoring case) when it is one of
    /// <paramref name="types"/>, otherwise null, which shows everything.
    /// </summary>
    public static string? SelectedType(string? requested, IReadOnlyList<ProfileTimelineType> types) =>
        string.IsNullOrWhiteSpace(requested)
            ? null
            : types.FirstOrDefault(t => string.Equals(t.Key, requested.Trim(), StringComparison.OrdinalIgnoreCase))?.Key;

    /// <summary>
    /// True when <paramref name="entry"/> matches the type filter <paramref name="selectedType"/>. With no type selected the
    /// timeline shows the highlights. By default (<paramref name="highlights"/> null or
    /// <see cref="ProfileHighlightChoices.Default"/>) that is everything except routine package releases (many, and not
    /// news), which show only when "Packages" is selected, and GitHub issues, which show only when "Issues" is selected
    /// (see <see cref="ProfileTimelineEntry.IsOutsideHighlights"/>). A package's first release and its major releases (a
    /// higher major version than every stable release before it, see <see cref="PackageReleases.IsMajorRelease"/>) are
    /// highlights, and so is a package's listing on the Umbraco Marketplace (<see cref="ProfileTimelineEntry.IsHighlightRelease"/>). A member can choose the sections their
    /// highlights are made of and add single items to them instead (see <see cref="ProfileHighlights.IsHighlight"/>).
    /// When <paramref name="hasTypeFilter"/> is false (the member has only one section, so there is no filter to pick
    /// the rest with) everything shows anyway. Hidden sections and items are already gone (see <see cref="ProfileDisplay.Apply"/>).
    /// </summary>
    public static bool IsShown(
        ProfileTimelineEntry entry, string? selectedType, bool hasTypeFilter = true, ProfileHighlightChoices? highlights = null) =>
        selectedType == null
            ? !hasTypeFilter || ProfileHighlights.IsHighlight(entry, highlights ?? ProfileHighlightChoices.Default)
            : entry.Group == selectedType;

    /// <summary>The type filter's options: the sections that have entries, in <see cref="PlatformActivityGroups.All"/> order.</summary>
    public static IReadOnlyList<ProfileTimelineType> Types(IEnumerable<ProfileTimelineEntry> entries)
    {
        var groups = entries.Select(e => e.Group).ToHashSet(StringComparer.Ordinal);
        return PlatformActivityGroups.All
            .Where(groups.Contains)
            .Select(g => new ProfileTimelineType(g, ProfileDisplay.SectionLabel(g)))
            .ToList();
    }
}

/// <summary>One item on the profile's timeline.</summary>
/// <param name="Group">The activity section it comes from (see <see cref="PlatformActivityGroups"/>).</param>
/// <param name="ActivityId">Its activity id, when it has one (what hidden, pinned and no-card items refer to).</param>
/// <param name="Url">Where it links to. Null for a meet-up without a page, and for a Codegarden attended.</param>
/// <param name="Meta">A short line of context, e.g. the blog it was posted on or the meet-up action.</param>
/// <param name="ImageUrl">A picture already known for it (a video's thumbnail), at its address on its own site; only our stored copy is shown.</param>
public sealed record ProfileTimelineEntry(
    string Group,
    string? ActivityId,
    string Title,
    string? Url,
    string? Description,
    DateTimeOffset Date,
    string? Meta,
    string? ImageUrl)
{
    /// <summary>The preview card to show, or null for a plain line. Set by <see cref="ProfileTimelinePreviewService"/>.</summary>
    public ProfileTimelineCard? Card { get; init; }

    /// <summary>
    /// A picture the member attached to the entry themselves (activity added by hand), already served from this site.
    /// When the member wants a card, it is the card's picture, ahead of <see cref="ImageUrl"/> and the page's own.
    /// </summary>
    public string? OwnImageUrl { get; init; }

    /// <summary>True for the release that is a package's very first (a brand-new package), which is a highlight.</summary>
    public bool IsNewPackage { get; init; }

    /// <summary>True for a talk the member gave: speaking at an event, or a talk they added by hand.</summary>
    public bool IsTalk { get; init; }

    /// <summary>True for an event the member hosted (whether or not they also spoke at it).</summary>
    public bool IsHosting { get; init; }

    /// <summary>
    /// True for a package's major release (e.g. 4.x to 5.0.0; pre-releases never are, see
    /// <see cref="PackageReleases.IsMajorRelease"/>), which is a highlight. Never set together with <see cref="IsNewPackage"/>.
    /// </summary>
    public bool IsMajorRelease { get; init; }

    /// <summary>
    /// True for a package being listed on the Umbraco Marketplace (an item in the Packages section linking to the
    /// package's Marketplace page, see <see cref="PackageReleases.IsMarketplaceListing"/>), which is a highlight.
    /// </summary>
    public bool IsMarketplaceListing => Group == PlatformActivityGroups.Packages && PackageReleases.IsMarketplaceListing(Url);

    /// <summary>
    /// True for a package item that is a highlight: its first release, a major one, or its listing on the Umbraco Marketplace.
    /// </summary>
    public bool IsHighlightRelease => IsNewPackage || IsMajorRelease || IsMarketplaceListing;

    /// <summary>True for a routine package release (not a highlight release): left out of the highlights, shown under "Packages".</summary>
    public bool IsRoutineRelease => Group == PlatformActivityGroups.Packages && !IsHighlightRelease;

    /// <summary>
    /// True for what the timeline's highlights leave out: routine package releases and GitHub issues. They show when
    /// their own section is picked in the type filter.
    /// </summary>
    public bool IsOutsideHighlights => IsRoutineRelease || Group == PlatformActivityGroups.Issues;

    /// <summary>True for an answer of the member's that was accepted as the solution of a forum topic.</summary>
    public bool IsSolution { get; init; }

    /// <summary>True for an event the member attended (in the Events section, with an icon of its own).</summary>
    public bool IsEventAttended { get; init; }

    /// <summary>True for a Codegarden the member attended (also <see cref="IsEventAttended"/>), with the ticket icon.</summary>
    public bool IsCodegarden { get; init; }

    /// <summary>
    /// True for a uProfile article featuring the member (in the Blog posts section, with an icon of its own). It is about
    /// them, not by them, so it is never counted as one of their blog posts. Told by its activity id
    /// (<see cref="ProfileUProfile.IsActivityId"/>), so a pinned copy is recognised too.
    /// </summary>
    public bool IsUProfile => Group == PlatformActivityGroups.Blog && ProfileUProfile.IsActivityId(ActivityId);

    /// <summary>True for a talk the member gave at one of Umbraco's events (in the Events section, with the talk icon).</summary>
    public bool IsEventTalk { get; init; }

    /// <summary>
    /// The icon for the entry: its section's, except for an accepted answer, an event attended (a ticket for a
    /// Codegarden, a calendar for any other), a talk at one of Umbraco's events and a uProfile.
    /// </summary>
    public string IconKey =>
        IsSolution ? "solved"
        : IsCodegarden ? CodegardenIconKey
        : IsEventAttended ? AttendedIconKey
        : IsEventTalk ? TalkIconKey
        : IsUProfile ? ProfileUProfile.IconKey
        : ProfileTimeline.IconKey(Group);

    /// <summary>The icon key of a Codegarden attended (see <c>_KindIcon.cshtml</c>).</summary>
    public const string CodegardenIconKey = "codegarden";

    /// <summary>The icon key of any other event attended (see <c>_KindIcon.cshtml</c>).</summary>
    public const string AttendedIconKey = "attended";

    /// <summary>The icon key of a talk (see <c>_KindIcon.cshtml</c>).</summary>
    public const string TalkIconKey = "talk";
}

/// <summary>A preview card for a timeline entry. <paramref name="ImageUrl"/> is always our stored copy (see <see cref="ProfileTimelineImageStore"/>).</summary>
public sealed record ProfileTimelineCard(string ImageUrl, string Title, string? Description);

/// <summary>A month on the timeline, e.g. "Mar 2026", with its entries newest first.</summary>
/// <param name="Key">The month as <c>yyyy-MM</c>, for ids.</param>
public sealed record ProfileTimelineMonth(string Label, string Key, IReadOnlyList<ProfileTimelineEntry> Entries);

/// <summary>An option of the timeline's type filter.</summary>
public sealed record ProfileTimelineType(string Key, string Label);

/// <summary>One page of the timeline: its <paramref name="Entries"/>, which page it is (from 1), how many pages there are, and how many entries match in all.</summary>
public sealed record ProfileTimelinePage(IReadOnlyList<ProfileTimelineEntry> Entries, int Page, int PageCount, int Total);

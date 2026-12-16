using System.Text.RegularExpressions;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// The rules of the Community activity block's wall of cards: how many entries it reads, which show at first and which
/// wait to be swapped in by <c>&lt;dc-community-activity&gt;</c>, and the colour of a card without a picture. No I/O, so
/// they can be tested on their own.
/// </summary>
public static partial class CommunityActivityWall
{
    /// <summary>
    /// The most cards on screen at once: two rows of five on the widest screens. Narrower screens show fewer of these
    /// (see <c>community-activity-block.css</c>); the rest wait like the pool does.
    /// </summary>
    public const int MaxVisible = 10;

    /// <summary>
    /// How many cards the wall reads and takes turns showing: the newest, whatever the block says, so there are always
    /// cards waiting to swap in.
    /// </summary>
    public const int MaxCards = 100;

    /// <summary>
    /// How many cards are on screen at once for the block's <c>Number of entries</c>: <see cref="MaxVisible"/> when it's
    /// empty (or 0), otherwise that, at most <see cref="MaxVisible"/>. Narrow screens still show only the rows they fit.
    /// </summary>
    public static int VisibleFor(int? requested) =>
        requested is > 0 ? Math.Min(requested.Value, MaxVisible) : MaxVisible;

    /// <summary>
    /// The newest entries about <paramref name="topics"/> different things, with the other people's entries about
    /// those same things (four people at one event): the cards the wall takes turns showing. Entries about a thing
    /// beyond the first <paramref name="topics"/> are left out.
    /// </summary>
    public static IReadOnlyList<ProfileFeedEntry> Pool(IReadOnlyList<ProfileFeedEntry> entries, int topics)
    {
        var kept = new HashSet<string>(StringComparer.Ordinal);
        var pool = new List<ProfileFeedEntry>();
        foreach (var entry in entries)
        {
            var topic = TopicOf(entry);
            if (!kept.Contains(topic))
            {
                if (kept.Count >= topics) continue;
                kept.Add(topic);
            }

            pool.Add(entry);
            if (pool.Count >= MaxCards) break;
        }

        return pool;
    }

    /// <summary>
    /// The entries the block renders in place (up to <see cref="MaxVisible"/>) and the rest (up to
    /// <see cref="MaxCards"/> in all), which wait in a template until the wall swaps them in. The shown ones are the
    /// newest with a <see cref="TopicOf">topic</see> of their own, preferring people not shown yet, so four people at one
    /// event make one card on screen and one busy person doesn't take up a row. Two cards about one thing are never
    /// shown together: with fewer different topics than slots, fewer cards are shown.
    /// </summary>
    public static (IReadOnlyList<ProfileFeedEntry> Shown, IReadOnlyList<ProfileFeedEntry> Waiting) Split(
        IReadOnlyList<ProfileFeedEntry> entries,
        int visible = MaxVisible)
    {
        var kept = entries.Take(MaxCards).ToList();
        var topics = new HashSet<string>(StringComparer.Ordinal);
        var people = new HashSet<Guid>();
        var shownAt = new List<int>();

        // Newest first, in two passes: a new topic by someone not on the wall yet, then a new topic by anyone.
        void Pick(Func<ProfileFeedEntry, bool> fits)
        {
            for (var i = 0; i < kept.Count && shownAt.Count < visible; i++)
            {
                if (shownAt.Contains(i) || !fits(kept[i])) continue;
                shownAt.Add(i);
                topics.Add(TopicOf(kept[i]));
                people.Add(kept[i].Person.MemberKey);
            }
        }

        Pick(e => !topics.Contains(TopicOf(e)) && !people.Contains(e.Person.MemberKey));
        Pick(e => !topics.Contains(TopicOf(e)));

        return (shownAt.Select(i => kept[i]).ToList(), Enumerable.Range(0, kept.Count).Except(shownAt).Select(i => kept[i]).ToList());
    }

    /// <summary>
    /// What a card is about, so the wall can keep cards about the same thing apart (<c>data-activity-topic</c>): its
    /// section and its first item's address, or its title when it has none (events attended have no link). Two people
    /// at the same event, or sharing the same post, have the same topic; two pull requests don't.
    /// </summary>
    public static string TopicOf(ProfileFeedEntry entry)
    {
        var first = entry.Items[0];
        var what = string.IsNullOrWhiteSpace(first.Url) ? first.Title : first.Url;
        return $"{entry.Group}|{what.Trim().TrimEnd('/').ToLowerInvariant()}";
    }

    /// <summary>
    /// The colour of a card's top when it has no picture (<c>community-activity__card--{tone}</c>): one per section, from
    /// the identity palette, so a wall of mixed activity reads at a glance.
    /// </summary>
    public static string ToneOf(string group) => group switch
    {
        PlatformActivityGroups.Blog => "pink",
        PlatformActivityGroups.Videos => "orange",
        PlatformActivityGroups.Packages => "yellow",
        PlatformActivityGroups.PullRequests => "blue",
        PlatformActivityGroups.Meetups => "lilac",
        PlatformActivityGroups.Forum => "smoke",
        PlatformActivityGroups.Social => "purple",
        _ => "smoke",
    };

    /// <summary>A block id fit to go in an id, a URL and the block's <c>&lt;style&gt;</c>; anything else gets <paramref name="fallback"/>.</summary>
    public static string SafeAnchor(string? anchor, string fallback) =>
        !string.IsNullOrEmpty(anchor) && AnchorPattern().IsMatch(anchor) ? anchor : fallback;

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex AnchorPattern();
}

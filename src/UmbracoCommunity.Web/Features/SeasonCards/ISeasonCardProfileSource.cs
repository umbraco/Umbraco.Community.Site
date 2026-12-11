using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>A member's profile exactly as an anonymous visitor to their public profile page sees it.</summary>
public interface ISeasonCardProfileSource
{
    /// <summary>The profile a visitor sees (identity only), or null when it is hidden or doesn't exist.</summary>
    Task<CommunityProfile?> GetVisibleProfileAsync(string handle, CancellationToken cancellationToken);

    /// <summary>
    /// What the model may be told about the member: built from the profile and timeline a visitor sees, or null when
    /// the profile is hidden or doesn't exist.
    /// </summary>
    /// <param name="handle">The member's GitHub handle.</param>
    /// <param name="sectionsOpenToAll">The tenant's "show enriched profile sections" setting: whether visitors see the activity.</param>
    /// <param name="seasonYear">The year being wrapped: the activity from it on is what the card is about, older activity only background.</param>
    /// <param name="cancellationToken">Cancels loading the profile.</param>
    Task<SeasonCardPromptInput?> GetPromptInputAsync(string handle, bool sectionsOpenToAll, int seasonYear, CancellationToken cancellationToken);

    /// <summary>
    /// The activity an anonymous visitor sees on the member's profile page, with the member's display choices applied
    /// (sections switched off, hidden items), or null when the visitor sees none: the profile is hidden or doesn't
    /// exist, the activity sections aren't open to visitors, or the timeline is still being built.
    /// </summary>
    /// <param name="handle">The member's GitHub handle.</param>
    /// <param name="sectionsOpenToAll">The tenant's "show enriched profile sections" setting: whether visitors see the activity.</param>
    /// <param name="cancellationToken">Cancels loading the profile.</param>
    Task<SeasonCardVisitorActivity?> GetVisitorActivityAsync(string handle, bool sectionsOpenToAll, CancellationToken cancellationToken);
}

/// <summary>The activity a visitor sees on a member's profile page (see <see cref="ISeasonCardProfileSource.GetVisitorActivityAsync"/>).</summary>
/// <param name="Timeline">The timeline entries shown.</param>
/// <param name="ForumStats">
/// The forum counts for the last 12 months the profile page's activity summary uses, or null when there are none or the
/// member switched the forum section off.
/// </param>
/// <param name="ActivityCounts">
/// The profile's exact counts for the last 12 months (see <see cref="ProfileActivityGraph.Summarise"/>), without those of
/// sections the member switched off; null when there are none. Issue comments and pull request reviews are only ever
/// counted, never listed, so the share page takes them from here.
/// </param>
public sealed record SeasonCardVisitorActivity(
    IReadOnlyList<ProfileTimelineEntry> Timeline,
    PlatformForumStats? ForumStats,
    IReadOnlyDictionary<string, int>? ActivityCounts = null);

using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Loads a profile the way the public profile page does for an anonymous visitor (<c>CommunityProfilePageController</c>):
/// a hidden profile is not loaded at all; the activity is only loaded when the tenant shows the sections to everyone,
/// and then with the member's display choices applied (sections switched off, hidden items, pins); the timeline is the
/// one the page draws from that. No hidden links, no owner or DevRel view, nothing read from the stores directly.
/// </summary>
public sealed class SeasonCardProfileSource : ISeasonCardProfileSource
{
    private readonly IProfileDataProvider _profileDataProvider;
    private readonly ProfileActivityService _profileActivityService;

    public SeasonCardProfileSource(IProfileDataProvider profileDataProvider, ProfileActivityService profileActivityService)
    {
        _profileDataProvider = profileDataProvider;
        _profileActivityService = profileActivityService;
    }

    public Task<CommunityProfile?> GetVisibleProfileAsync(string handle, CancellationToken cancellationToken) =>
        _profileDataProvider.GetProfileAsync(handle, includeHidden: false, cancellationToken);

    public async Task<SeasonCardPromptInput?> GetPromptInputAsync(string handle, bool sectionsOpenToAll, int seasonYear, CancellationToken cancellationToken)
    {
        var profile = await GetVisibleProfileAsync(handle, cancellationToken);
        if (profile == null)
        {
            return null;
        }

        var (shown, activity) = await VisitorViewAsync(profile, sectionsOpenToAll, cancellationToken);
        return SeasonCardPromptInput.From(shown, activity?.Timeline ?? [], activity?.ActivityCounts, seasonYear);
    }

    public async Task<SeasonCardVisitorActivity?> GetVisitorActivityAsync(string handle, bool sectionsOpenToAll, CancellationToken cancellationToken)
    {
        var profile = await GetVisibleProfileAsync(handle, cancellationToken);
        return profile == null ? null : (await VisitorViewAsync(profile, sectionsOpenToAll, cancellationToken)).Activity;
    }

    // The profile and activity the profile page shows an anonymous visitor; the activity is null when they see none.
    private async Task<(CommunityProfile Profile, SeasonCardVisitorActivity? Activity)> VisitorViewAsync(
        CommunityProfile profile, bool sectionsOpenToAll, CancellationToken cancellationToken)
    {
        // An anonymous visitor is never the owner and never in a member group.
        if (!ProfileAccessService.CanSeeEnrichedSections(sectionsOpenToAll, isOwnProfile: false, isInEarlyAccess: false))
        {
            return (profile, null);
        }

        // The activity comes from the same cache the profile page uses (ProfileActivityService).
        var shown = ProfileDisplay.Apply(await _profileActivityService.EnrichAsync(profile, cancellationToken));

        // While the timeline is still being built the page shows a progress bar instead of it. The forum and activity
        // counts are the ones the page's activity summary shows (ProfileDisplay.Apply drops those of switched-off sections).
        return (shown, shown.JudgingProgress == null
            ? new SeasonCardVisitorActivity(ProfileTimeline.Entries(shown), shown.ForumStats, shown.ActivityCounts)
            : null);
    }
}

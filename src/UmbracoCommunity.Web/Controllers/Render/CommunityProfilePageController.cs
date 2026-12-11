using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Controllers;
using Umbraco.Extensions;
using UmbracoCommunity.SearchTracker.Recording;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.SeasonCards.Svg;
using UmbracoCommunity.Web.Models.Pages;
using UmbracoCommunity.Web.Models.PublishedModels;
using UmbracoCommunity.Web.Routing;

namespace UmbracoCommunity.Web.Controllers.Render;

public class CommunityProfilePageController : RenderController
{
    private readonly ProfileAccessService _profileAccessService;
    private readonly ProfileActivityService _profileActivityService;
    private readonly ProfileTimelinePreviewService _timelinePreviewService;
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly SeasonCardTenant _seasonCardTenant;
    private readonly SeasonCardService _seasonCards;
    private readonly SeasonCardInvitations _seasonCardInvitations;

    public CommunityProfilePageController(
        ILogger<CommunityProfilePageController> logger,
        ICompositeViewEngine compositeViewEngine,
        IUmbracoContextAccessor umbracoContextAccessor,
        ProfileAccessService profileAccessService,
        ProfileActivityService profileActivityService,
        ProfileTimelinePreviewService timelinePreviewService,
        IPublishedUrlProvider publishedUrlProvider,
        SeasonCardTenant seasonCardTenant,
        SeasonCardService seasonCards,
        SeasonCardInvitations seasonCardInvitations)
        : base(logger, compositeViewEngine, umbracoContextAccessor)
    {
        _profileAccessService = profileAccessService;
        _profileActivityService = profileActivityService;
        _timelinePreviewService = timelinePreviewService;
        _publishedUrlProvider = publishedUrlProvider;
        _seasonCardTenant = seasonCardTenant;
        _seasonCards = seasonCards;
        _seasonCardInvitations = seasonCardInvitations;
    }

    [NonAction]
    public sealed override IActionResult Index() => throw new NotImplementedException();

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var currentPage = CurrentPage ?? throw new InvalidOperationException($"Cannot build view model as {nameof(CurrentPage)} is null.");

        // A season card's share page is routed to this page too (see SeasonCardContentFinder), for the tenant's layout.
        if (HttpContext.Items[SeasonCardContentFinder.ShareItemKey] is SeasonCardShare share)
        {
            return View("~/Views/SeasonCard.cshtml", new SeasonCardPageViewModel(currentPage)
            {
                DisplayName = share.DisplayName,
                SeasonYear = share.SeasonYear,
                AnimalName = share.AnimalName,
                Reason = share.Reason,
                Story = share.Story,
                AvatarUrl = share.AvatarUrl,
                Svg = SeasonCardSvgSanitizer.ForDisplay(share.Svg, share.AnimalName),
                ProfileUrl = _seasonCardTenant.ProfileUrl(currentPage, share.Handle),
                Stats = await _seasonCards.GetYearStatsAsync(share, SeasonCardTenant.SectionsOpenToAll(currentPage), cancellationToken),
                CallToAction = await _seasonCardInvitations.ForSharePageAsync(currentPage),
            });
        }

        // The bare page URL (no handle segment) is only ever reached via Umbraco's built-in
        // content finder, not CommunityProfileContentFinder (which requires a trailing
        // segment) — there's nothing to render at that URL, so 404 rather than throw.
        if (HttpContext.Items[CommunityProfileContentFinder.HandleItemKey] is not string handle)
        {
            return NotFound();
        }

        // A hidden profile is loaded only for its signed-in owner; everyone else gets null,
        // exactly as for a handle with no profile.
        var viewable = await _profileAccessService.GetViewableProfileAsync(handle, cancellationToken);
        var isOwnProfile = await _profileAccessService.IsOwnProfileAsync(handle);

        // No profile to show (never set up, hidden from this viewer, or deleted by its member): the page still renders
        // its "claim this profile" invitation, but answers 404 so the address isn't treated as a real page.
        if (viewable.Profile == null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        // Only an existing profile has sections to show.
        var access = viewable.Profile != null
            ? await _profileAccessService.ResolveAsync(currentPage, handle)
            : EnrichedSectionsAccess.None;

        // Activity is only loaded for a viewer who may see it; everyone else gets the page as it was.
        // The member's choices of what the sections show (sections off, hidden and pinned items) apply on top.
        var enriched = viewable.Profile != null && access.Show
            ? await _profileActivityService.EnrichAsync(viewable.Profile, cancellationToken)
            : null;
        var profile = enriched != null ? ProfileDisplay.Apply(enriched) : viewable.Profile;

        // The timeline and the activity graph are built from the activity shown, so they sit behind the same gate.
        IReadOnlyList<ProfileTimelineEntry> timeline = [];
        ProfileActivityGraph? graph = null;
        var isBuilding = profile is { JudgingProgress: not null } && access.Show;
        if (profile != null && access.Show && !isBuilding)
        {
            timeline = ProfileTimeline.Entries(profile);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var built = ProfileActivityGraph.Build(timeline.Select(e => e.Date), today)
                with { Summary = ProfileActivityGraph.Summarise(timeline, today, profile.ForumStats, profile.ActivityCounts) };
            graph = built.IsEmpty ? null : built;
        }

        // The timeline pages through the member's full history (older activity from the cache, see ProfileHistory); the
        // graph above stays on the last 12 months. A page request never fetches the history: when it isn't cached yet the
        // timeline has the usual items and a background fill is queued, except for bots.
        var fullTimeline = timeline;
        if (enriched != null && timeline.Count > 0)
        {
            var full = await _profileActivityService.GetFullActivityAsync(enriched, mayFill: !SearchClient.IsBot(HttpContext), cancellationToken);
            if (!ReferenceEquals(full.Profile, enriched))
            {
                fullTimeline = ProfileTimeline.Entries(ProfileDisplay.Apply(full.Profile));
            }
        }

        var timelineTypes = ProfileTimeline.Types(fullTimeline);
        var timelineType = ProfileTimeline.SelectedType(Request.Query[ProfileTimeline.TypeQueryKey].FirstOrDefault(), timelineTypes);

        // Only the entries on the shown page get preview cards, so outside work is spent on what is actually in view.
        var timelinePage = ProfileTimeline.Paginate(fullTimeline, timelineType, timelineTypes.Count > 1, Request.Query[ProfileTimeline.PageQueryKey].FirstOrDefault(), profile?.HighlightChoices);

        // The Featured strip's pictures are found the same way as the timeline's cards, in the same batch (one wait,
        // one budget), Featured first as it is above the fold.
        var featured = profile != null ? ProfileFeatured.Highlights(profile) : [];
        var featuredLookups = ProfileFeatured.ImageLookups(featured);
        var timelineLookups = profile != null && access.Show ? timelinePage.Entries : [];
        IReadOnlyList<ProfileTimelineEntry> carded = featuredLookups.Count + timelineLookups.Count > 0
            ? await _timelinePreviewService.AddCardsAsync([.. featuredLookups, .. timelineLookups], cancellationToken)
            : [];
        featured = ProfileFeatured.WithImages(featured, carded.Take(featuredLookups.Count).ToList());
        var pageEntries = timelineLookups.Count > 0 ? carded.Skip(featuredLookups.Count).ToList() : timelinePage.Entries;
        var viewModel = new CommunityProfilePageViewModel(currentPage)
        {
            Handle = handle,
            Profile = profile,
            Featured = featured,
            IsOwnProfile = isOwnProfile,
            IsHiddenPreview = viewable.IsHiddenPreview,
            AccountPageUrl = isOwnProfile
                ? currentPage.GetSingletonPage<AccountPage>()?.Url(_publishedUrlProvider)
                : null,
            // The "claim this profile" link goes to the onboarding page, where every GitHub sign-in starts. Only for
            // signed-out visitors, and only when the tenant has an onboarding page.
            OnboardingPageUrl = viewable.Profile == null && User.Identity?.IsAuthenticated != true
                ? currentPage.GetSingletonPage<OnboardingPage>()?.Url(_publishedUrlProvider)
                : null,
            ShowEnrichedSections = access.Show,
            Timeline = ProfileTimeline.ByMonth(pageEntries),
            TimelineTypes = timelineTypes,
            TimelineType = timelineType,
            TimelinePage = timelinePage.Page,
            TimelinePageCount = timelinePage.PageCount,
            TimelineTotal = timelinePage.Total,
            ActivityGraph = graph,
            JudgingProgress = isBuilding ? profile!.JudgingProgress : null,
            // Nothing found at all, not just everything hidden by the member (that already shows what they chose).
            HasNoActivity = enriched != null && !isBuilding && ProfileTimeline.Entries(enriched).Count == 0,
            IsGated = access.IsGated,
        };

        return CurrentTemplate(viewModel);
    }
}

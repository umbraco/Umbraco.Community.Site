using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Feed;

namespace UmbracoCommunity.Web.Controllers.Api;

/// <summary>
/// "Load more" of the Community activity block: renders a page of the feed for the tenant of the
/// page the block is on, as the same HTML the block renders (<c>Views/Partials/Profiles/_ActivityFeed.cshtml</c>), for
/// <c>&lt;dc-community-activity&gt;</c> to put in place. Not cached: hiding something must take it out at once.
/// </summary>
[ApiController]
[Route(CommunityActivityLinks.ApiPath)]
public class CommunityActivityApiController(
    IUmbracoContextFactory umbracoContextFactory,
    IPublishedUrlProvider publishedUrlProvider,
    ProfileFeedService feedService,
    TimeProvider timeProvider) : Controller
{
    public const string PartialViewPath = "~/Views/Partials/Profiles/_ActivityFeed.cshtml";

    [HttpGet("{pageKey:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPage(
        Guid pageKey,
        [FromQuery] string? before = null,
        [FromQuery] int? take = null,
        [FromQuery] string? anchor = null,
        [FromQuery] int? level = null,
        CancellationToken cancellationToken = default)
    {
        using var contextReference = umbracoContextFactory.EnsureUmbracoContext();
        var page = contextReference.UmbracoContext.Content?.GetById(pageKey);
        if (page is null)
        {
            return NotFound();
        }

        var tenant = ProfileTenant.From(page.Root() ?? page, publishedUrlProvider);
        var beforeDay = ProfileFeed.ParseBefore(before);
        var pageSize = ProfileFeed.PageSizeFor(take);
        var feed = tenant.ListsProfiles
            ? await feedService.GetPageAsync(tenant, beforeDay, pageSize, cancellationToken)
            : ProfileFeedPage.Empty;

        var pageUrl = page.Url(publishedUrlProvider);
        var view = CommunityActivityFeedView.Create(
            feed,
            tenant.ListsProfiles,
            beforeDay,
            DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime),
            CommunityActivityLinks.SafeAnchor(anchor, "community-activity"),
            level == 2 ? 2 : 3,
            showLoadMore: true,
            pageKey,
            pageUrl,
            QueryString.Empty,
            pageSize);

        Response.Headers.CacheControl = "no-store";
        return PartialView(PartialViewPath, view);
    }
}

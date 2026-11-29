using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Slugs;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Routing;

/// <summary>
/// Intercepts requests under the tenant's single Community Profile page and resolves the
/// trailing path segment (the profile's address, see <see cref="MemberProfileStore.ResolveSlugAsync"/>)
/// to the member's GitHub handle, stashing the handle for the render controller. The handle of a
/// profile with another address now redirects permanently to that address (an address a member left
/// is free, so it doesn't redirect). A segment that is no profile's is passed on as a handle, as before.
/// Mirrors <see cref="DocumentationContentFinder"/>'s tenant-scoping and remainder-segment
/// technique, simplified since <c>CommunityProfilePage</c> is a singleton (one node, not many).
/// </summary>
/// <remarks>
/// Only matches when the segment looks like a plausible address (GitHub's username rules, see <see cref="ProfileSlug"/>) — anything
/// else (garbage paths, multiple segments) falls through to the normal 404 flow instead of
/// showing a "claim this profile" CTA for input that could never be a real handle.
/// </remarks>
public class CommunityProfileContentFinder : IContentFinder
{
    public const string HandleItemKey = "CommunityProfile:Handle";

    private readonly IUmbracoContextAccessor _umbracoContextAccessor;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IServiceScopeFactory _serviceScopeFactory;

    public CommunityProfileContentFinder(
        IUmbracoContextAccessor umbracoContextAccessor,
        IHttpContextAccessor httpContextAccessor,
        IServiceScopeFactory serviceScopeFactory)
    {
        _umbracoContextAccessor = umbracoContextAccessor;
        _httpContextAccessor = httpContextAccessor;
        _serviceScopeFactory = serviceScopeFactory;
    }

    public async Task<bool> TryFindContent(IPublishedRequestBuilder request)
    {
        if (!_umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext))
        {
            return false;
        }

        var rootContentId = request.Domain?.ContentId;
        CommunityProfilePage? profilePage;

        if (rootContentId is not null
            && umbracoContext.Content?.GetById(rootContentId.Value) is { } tenantRoot)
        {
            profilePage = tenantRoot.DescendantsOrSelf<CommunityProfilePage>().FirstOrDefault();
        }
        else
        {
            // Local/single-tenant setups without a domain binding — walk all root nodes via
            // a scoped IPublishedContentQuery (content finders are singletons; the query is scoped).
            using var scope = _serviceScopeFactory.CreateScope();
            var contentQuery = scope.ServiceProvider.GetRequiredService<IPublishedContentQuery>();
            profilePage = contentQuery.ContentAtRoot()
                .SelectMany(r => r.DescendantsOrSelf<CommunityProfilePage>())
                .FirstOrDefault();
        }

        if (profilePage == null)
        {
            return false;
        }

        var pageUrl = profilePage.Url(mode: UrlMode.Relative);
        if (string.IsNullOrEmpty(pageUrl) || pageUrl == "#")
        {
            return false;
        }

        var normalised = pageUrl.TrimEnd('/');
        var requestPath = request.Uri.AbsolutePath;

        if (!requestPath.StartsWith(normalised + "/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segment = requestPath[(normalised.Length + 1)..].Trim('/');
        if (string.IsNullOrEmpty(segment) || segment.Contains('/') || !ProfileSlug.IsValid(segment))
        {
            return false;
        }

        ProfileSlugMatch? match;
        using (var scope = _serviceScopeFactory.CreateScope())
        {
            match = await scope.ServiceProvider.GetRequiredService<MemberProfileStore>().ResolveSlugAsync(segment);
        }

        // The handle of a profile that has its own address now: send visitors (and search engines) to that address,
        // keeping the query (timeline type and page). Only for a profile that is shown, so a hidden profile's address
        // isn't given away.
        if (match is { IsCurrent: false, IsVisible: true })
        {
            request.SetRedirectPermanent($"{normalised}/{Uri.EscapeDataString(match.Slug)}/{request.Uri.Query}");
            return true;
        }

        request.SetPublishedContent(profilePage);

        // The current address gives its owner's handle. Anything else (no profile, or a hidden profile's handle) is
        // passed on as a handle, so the page renders exactly as it did before addresses could change.
        var handle = match is { IsCurrent: true } ? match.Handle : segment;

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is not null)
        {
            httpContext.Items[HandleItemKey] = handle;
        }

        return true;
    }
}

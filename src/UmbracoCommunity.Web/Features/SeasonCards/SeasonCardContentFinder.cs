using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Finds a season card's share page, <c>{tenant root}/wrapped/{shareId}</c>. Like <c>CommunityProfileContentFinder</c>, it
/// routes the request to the tenant's Community Profile page (so the page gets that tenant's layout, menu and footer)
/// and leaves the card in <see cref="HttpContext.Items"/> under <see cref="ShareItemKey"/>, where
/// <c>CommunityProfilePageController</c> and <c>SeoDataService</c> pick it up. It finds nothing (so the request gets the
/// tenant's normal not-found page) when the feature is off, there is no such card, or the member's profile is hidden.
/// </summary>
public class SeasonCardContentFinder : IContentFinder
{
    public const string ShareItemKey = "SeasonCard:Share";

    private readonly IUmbracoContextAccessor _umbracoContextAccessor;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IOptionsMonitor<SeasonCardOptions> _options;

    public SeasonCardContentFinder(
        IUmbracoContextAccessor umbracoContextAccessor,
        IHttpContextAccessor httpContextAccessor,
        IOptionsMonitor<SeasonCardOptions> options)
    {
        _umbracoContextAccessor = umbracoContextAccessor;
        _httpContextAccessor = httpContextAccessor;
        _options = options;
    }

    public async Task<bool> TryFindContent(IPublishedRequestBuilder request)
    {
        if (!_options.CurrentValue.Enabled
            || _httpContextAccessor.HttpContext is not { } httpContext
            || !_umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext)
            || umbracoContext.Content is not { } content)
        {
            return false;
        }

        IEnumerable<IPublishedContent> roots = request.Domain?.ContentId is { } rootId && content.GetById(rootId) is { } domainRoot
            ? [domainRoot]
            : httpContext.RequestServices.GetRequiredService<IPublishedContentQuery>().ContentAtRoot();

        var path = request.Uri.AbsolutePath;
        foreach (var root in roots)
        {
            if (ShareIdFor(path, root.Url(mode: UrlMode.Relative)) is not { } shareId)
            {
                continue;
            }

            var profilePage = root.DescendantsOrSelf<CommunityProfilePage>().FirstOrDefault();
            if (profilePage == null)
            {
                continue;
            }

            var share = await httpContext.RequestServices.GetRequiredService<SeasonCardService>()
                .GetShareAsync(shareId, httpContext.RequestAborted);
            if (share == null)
            {
                return false;
            }

            request.SetPublishedContent(profilePage);
            httpContext.Items[ShareItemKey] = share;
            return true;
        }

        return false;
    }

    /// <summary>The share id in <paramref name="path"/> when it is <c>{rootUrl}/wrapped/{shareId}</c> (a trailing slash allowed).</summary>
    internal static string? ShareIdFor(string path, string? rootUrl)
    {
        if (string.IsNullOrEmpty(rootUrl) || rootUrl == "#" || rootUrl.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        var prefix = $"{rootUrl.TrimEnd('/')}/{SeasonCardRoutes.Segment}/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var shareId = path[prefix.Length..].TrimEnd('/');
        return SeasonCardService.IsShareId(shareId) ? shareId : null;
    }
}

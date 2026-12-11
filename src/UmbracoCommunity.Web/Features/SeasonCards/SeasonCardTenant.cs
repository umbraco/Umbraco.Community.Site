using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Finds the tenant a request belongs to when there is no routed content (the season card API): the root whose domain
/// matches the request, else the first root, as <c>RobotsController</c> does for local setups without domains.
/// </summary>
public sealed class SeasonCardTenant
{
    private readonly IUmbracoContextFactory _umbracoContextFactory;
    private readonly IPublishedContentQuery _publishedContentQuery;
    private readonly IPublishedUrlProvider _publishedUrlProvider;

    public SeasonCardTenant(
        IUmbracoContextFactory umbracoContextFactory,
        IPublishedContentQuery publishedContentQuery,
        IPublishedUrlProvider publishedUrlProvider)
    {
        _umbracoContextFactory = umbracoContextFactory;
        _publishedContentQuery = publishedContentQuery;
        _publishedUrlProvider = publishedUrlProvider;
    }

    /// <summary>The request's tenant's setting for whether visitors see profile activity.</summary>
    public bool SectionsOpenToAll(Uri requestUri) => WithRoot(requestUri, root => root != null && SectionsOpenToAll(root));

    /// <summary>The absolute share page URL of a card under the request's tenant.</summary>
    public string? ShareUrl(Uri requestUri, string shareId) =>
        WithRoot(requestUri, root => root == null ? null : ShareUrl(root, requestUri, shareId));

    private T WithRoot<T>(Uri requestUri, Func<IPublishedContent?, T> use)
    {
        using var reference = _umbracoContextFactory.EnsureUmbracoContext();
        var umbracoContext = reference.UmbracoContext;

        var domains = umbracoContext.Domains?.GetAll(includeWildcards: false) ?? [];
        var domain = DomainUtilities.SelectDomain(domains, requestUri);
        var root = (domain is not null ? umbracoContext.Content?.GetById(domain.ContentId) : null)
            ?? _publishedContentQuery.ContentAtRoot().FirstOrDefault();
        return use(root);
    }

    /// <summary>The tenant's "show enriched profile sections" setting, read from <paramref name="content"/>'s site settings.</summary>
    public static bool SectionsOpenToAll(IPublishedContent content) => content.GetSiteSettings()?.ShowEnrichedProfileSections ?? false;

    /// <summary>The absolute share page URL of a card under the tenant of <paramref name="content"/>.</summary>
    public string? ShareUrl(IPublishedContent content, Uri requestUri, string shareId)
    {
        var root = content.Root();
        if (root == null)
        {
            return null;
        }

        var rootUrl = root.Url(_publishedUrlProvider, mode: UrlMode.Relative);
        if (string.IsNullOrEmpty(rootUrl) || rootUrl == "#")
        {
            rootUrl = "/";
        }

        return new Uri(requestUri, SeasonCardRoutes.SharePath(rootUrl, shareId)).ToString();
    }

    /// <summary>The site-relative public profile URL of <paramref name="handle"/> under the tenant of <paramref name="content"/>.</summary>
    public string? ProfileUrl(IPublishedContent content, string handle)
    {
        var profilePage = content.GetSingletonPage<CommunityProfilePage>();
        var path = profilePage?.Url(_publishedUrlProvider, mode: UrlMode.Relative);
        return string.IsNullOrEmpty(path) || path == "#" ? null : $"{path.TrimEnd('/')}/{Uri.EscapeDataString(handle)}";
    }
}

using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// <see cref="ICommunityProfilePageUrl"/> from published content: the <see cref="CommunityProfilePage"/> under the
/// Community tenant's root (the root of type <see cref="Home"/>), as an absolute URL when the tenant has a domain.
/// </summary>
public sealed class CommunityProfilePageUrl : ICommunityProfilePageUrl
{
    private readonly IUmbracoContextFactory _umbracoContextFactory;
    private readonly IPublishedContentQuery _publishedContentQuery;
    private readonly IPublishedUrlProvider _publishedUrlProvider;

    public CommunityProfilePageUrl(
        IUmbracoContextFactory umbracoContextFactory,
        IPublishedContentQuery publishedContentQuery,
        IPublishedUrlProvider publishedUrlProvider)
    {
        _umbracoContextFactory = umbracoContextFactory;
        _publishedContentQuery = publishedContentQuery;
        _publishedUrlProvider = publishedUrlProvider;
    }

    public string? Get()
    {
        using var reference = _umbracoContextFactory.EnsureUmbracoContext();
        var root = _publishedContentQuery.ContentAtRoot().FirstOrDefault(r => r.ContentType.Alias == Home.ModelTypeAlias);
        var profilePage = root?.DescendantsOrSelf<CommunityProfilePage>().FirstOrDefault();
        var url = profilePage?.Url(_publishedUrlProvider, mode: UrlMode.Absolute);
        return string.IsNullOrEmpty(url) || url == "#" ? null : url.TrimEnd('/') + "/";
    }
}

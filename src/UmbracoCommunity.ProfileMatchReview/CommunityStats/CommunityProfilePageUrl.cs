using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// <see cref="ICommunityProfilePageUrl"/> from published content: the <see cref="CommunityProfilePage"/> under the
/// Community tenant's root (the root of type <see cref="Home"/>), as an absolute URL when the tenant has a domain; Wrapped
/// share pages under that root.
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
        var url = ProfilePage()?.Url(_publishedUrlProvider, mode: UrlMode.Absolute);
        return Usable(url) ? url!.TrimEnd('/') + "/" : null;
    }

    public string? GetWrappedUrl()
    {
        using var reference = _umbracoContextFactory.EnsureUmbracoContext();
        if (ProfilePage()?.Root() is not { } root)
        {
            return null;
        }

        var rootUrl = root.Url(_publishedUrlProvider, mode: UrlMode.Absolute);
        return Usable(rootUrl) ? SeasonCardRoutes.SharePath(rootUrl!, string.Empty) : null;
    }

    private IPublishedContent? ProfilePage() =>
        _publishedContentQuery.ContentAtRoot()
            .FirstOrDefault(r => r.ContentType.Alias == Home.ModelTypeAlias)
            ?.DescendantsOrSelf<CommunityProfilePage>()
            .FirstOrDefault();

    private static bool Usable(string? url) => !string.IsNullOrEmpty(url) && url != "#";
}

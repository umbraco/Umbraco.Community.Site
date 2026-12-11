using Microsoft.AspNetCore.Http;
using Schema.NET;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Features.Sessionize.Infrastructure;
using UmbracoCommunity.Web.Models.PublishedModels;
using UmbracoCommunity.Web.Models.ViewModels.Components;
using UmbracoCommunity.Web.Routing;
using UmbracoCommunity.Web.Services.Documentation;
using UmbracoCommunity.Web.Utilities;
using UmbracoCommunity.Web.ViewModelBuilders;
using UmbracoCommunity.Web.ViewModelBuilders.Schema;

namespace UmbracoCommunity.Web.Services;

internal class SeoDataService : ViewModelBuilderBase, ISeoDataService
{
    private readonly IImageUrlBuilder _imageUrlBuilder;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly SessionizeApiClient _sessionizeApiClient;
    private readonly OrganizationSchemaBuilder _organizationSchemaBuilder;
    private readonly ArticleSchemaBuilder _articleSchemaBuilder;
    private readonly BreadcrumbSchemaBuilder _breadcrumbSchemaBuilder;
    private readonly UrlUtilities _urlUtilities;
    private readonly IDocumentationService _documentationService;
    private readonly ProfileAccessService _profileAccessService;
    private readonly IImageUrlGenerator _imageUrlGenerator;

    public SeoDataService(
        IImageUrlBuilder imageUrlBuilder,
        IHttpContextAccessor httpContextAccessor,
        SessionizeApiClient sessionizeApiClient,
        OrganizationSchemaBuilder organizationSchemaBuilder,
        ArticleSchemaBuilder articleSchemaBuilder,
        BreadcrumbSchemaBuilder breadcrumbSchemaBuilder,
        UrlUtilities urlUtilities,
        IDocumentationService documentationService,
        ProfileAccessService profileAccessService,
        IImageUrlGenerator imageUrlGenerator)
    {
        _imageUrlBuilder = imageUrlBuilder;
        _httpContextAccessor = httpContextAccessor;
        _sessionizeApiClient = sessionizeApiClient;
        _organizationSchemaBuilder = organizationSchemaBuilder;
        _articleSchemaBuilder = articleSchemaBuilder;
        _breadcrumbSchemaBuilder = breadcrumbSchemaBuilder;
        _urlUtilities = urlUtilities;
        _documentationService = documentationService;
        _profileAccessService = profileAccessService;
        _imageUrlGenerator = imageUrlGenerator;
    }

    public async Task<MetaTagsViewModel> BuildAsync(IPublishedContent currentPage)
    {
        var viewModel = new MetaTagsViewModel
        {
            Name = currentPage.Name
        };

        var siteSettings = currentPage.GetSiteSettings();
        viewModel.SiteName = siteSettings?.SiteName;

        if (currentPage is ICompositionSeo contentModel)
        {
            viewModel.MetaTitle = string.IsNullOrEmpty(contentModel.MetaTitle) ? currentPage.Name : contentModel.MetaTitle;
            viewModel.MetaDescription = contentModel.MetaDescription ?? string.Empty;

            var socialSettings = currentPage.GetSocialSettings(siteSettings);
            viewModel.OpenGraphImageUrl = GetOpenGraphImageUrl(contentModel.OgImage, socialSettings);
            viewModel.Robots = contentModel.Robots ?? string.Empty;
            viewModel.CanonicalUrl = GetCanonicalUrl(contentModel);

            AddPageQuery(viewModel);
            AddBaseSchema(viewModel, contentModel, socialSettings, currentPage);

            await ApplySessionOpenGraphOverridesAsync(viewModel);
        }
        else
        {
            viewModel.MetaTitle = currentPage.Name;
        }

        // A single Documentation node serves every docs URL, so the node-derived title/canonical
        // above are identical for all of them. Override per resolved article/section.
        ApplyDocumentationOverrides(viewModel, currentPage);

        // Same story for the single CommunityProfilePage node — every member's profile URL
        // binds to it, so the node-derived title above is identical for all of them too.
        await ApplyCommunityProfileOverridesAsync(viewModel, currentPage);

        ApplyProfileDirectoryOverrides(viewModel, currentPage);
        // A season card's share page is routed to that same node (see SeasonCardContentFinder).
        ApplySeasonCardOverrides(viewModel, currentPage);

        return viewModel;
    }

    /// <summary>
    /// The profile directory is only indexed once the tenant shows the profile sections to everyone. Until then it lists no
    /// one and stays out of search engines. Profiles aren't in the sitemap, so this page is how search engines find them.
    /// </summary>
    private static void ApplyProfileDirectoryOverrides(MetaTagsViewModel viewModel, IPublishedContent currentPage)
    {
        if (currentPage is not CommunityDirectoryPage
            || currentPage.GetSiteSettings()?.ShowEnrichedProfileSections == true)
        {
            return;
        }

        viewModel.Robots = "noindex, follow";
    }

    private void ApplyDocumentationOverrides(MetaTagsViewModel viewModel, IPublishedContent currentPage)
    {
        // Every docs URL binds to the Documentation node — the root via normal routing, sub-paths via
        // DocumentationContentFinder. Gate on the node type so the root (no path-segments item) is covered too.
        if (currentPage is not UmbracoCommunity.Web.Models.PublishedModels.Documentation)
        {
            return;
        }

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return;
        }

        var segments = httpContext.Items.TryGetValue(DocumentationContentFinder.PathSegmentsItemKey, out var raw)
            && raw is string[] s
            ? s
            : Array.Empty<string>();

        // Canonical is the actual request URL (the node URL would collapse every doc page onto
        // /docs/). Normalise to a trailing slash so /x and /x/ don't read as duplicate content.
        var request = httpContext.Request;
        var path = request.Path.HasValue ? request.Path.Value! : "/";
        if (!path.EndsWith('/'))
        {
            path += "/";
        }

        viewModel.CanonicalUrl = $"{request.Scheme}://{request.Host}{path}";

        if (segments.Length == 0)
        {
            // Root /docs/ — the node is named "Docs"; present a fuller title for the landing page.
            viewModel.MetaTitle = DocumentationService.RootDisplayTitle;
            return;
        }

        var resolution = _documentationService.Resolve(segments);
        if (resolution.IsNotFound)
        {
            return;
        }

        string? title = null;
        string? description = null;
        if (resolution.Article is { } article)
        {
            title = article.Title;
            description = article.Excerpt;
        }
        else if (resolution.Section is { } section)
        {
            title = section.Title;
            description = section.Intro?.Excerpt;
        }

        if (!string.IsNullOrWhiteSpace(title))
        {
            viewModel.MetaTitle = title!;
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            viewModel.MetaDescription = description!.Length > 200
                ? description[..197] + "..."
                : description;
        }
    }

    private async Task ApplyCommunityProfileOverridesAsync(MetaTagsViewModel viewModel, IPublishedContent currentPage)
    {
        if (currentPage is not CommunityProfilePage)
        {
            return;
        }

        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext is null)
        {
            return;
        }

        if (httpContext.Items[CommunityProfileContentFinder.HandleItemKey] is not string handle)
        {
            return;
        }

        // Canonical is the actual request URL (the node URL would collapse every profile onto
        // the same bare page URL). Normalise to a trailing slash so /x and /x/ don't read as
        // duplicate content — same convention as the Documentation override above.
        var request = httpContext.Request;
        var path = request.Path.HasValue ? request.Path.Value! : "/";
        if (!path.EndsWith('/'))
        {
            path += "/";
        }

        viewModel.CanonicalUrl = $"{request.Scheme}://{request.Host}{path}";

        // Same rules as the page itself: a hidden profile is loaded only for its owner.
        var viewable = await _profileAccessService.GetViewableProfileAsync(handle);
        if (viewable.Profile is null)
        {
            return;
        }

        viewModel.MetaTitle = viewable.Profile.Identity.DisplayName;

        // The owner's preview of their hidden profile must not be indexed.
        if (viewable.IsHiddenPreview)
        {
            viewModel.Robots = "noindex, follow";
            return;
        }

        // A page that shows the enriched sections only to an early access member on their own
        // profile must not be indexed. Everyone else gets the page exactly as before.
        var access = await _profileAccessService.ResolveAsync(currentPage, handle);
        if (access.IsGated)
        {
            viewModel.Robots = "noindex, follow";
            return;
        }

        // Share previews and structured data are for the page everyone sees, which is only the case
        // once the tenant has opened the profile sections to everyone.
        if (ProfileSeo.IsPubliclyVisible(viewable, access))
        {
            ApplyPublicProfileSeo(viewModel, viewable.Profile);
        }
    }

    private void ApplySeasonCardOverrides(MetaTagsViewModel viewModel, IPublishedContent currentPage)
    {
        if (currentPage is not CommunityProfilePage
            || _httpContextAccessor.HttpContext is not { } httpContext
            || httpContext.Items[SeasonCardContentFinder.ShareItemKey] is not SeasonCardShare share)
        {
            return;
        }

        var request = httpContext.Request;
        viewModel.MetaTitle = SeasonCardText.ShareTitle(share.DisplayName, share.SeasonYear, share.AnimalName);
        viewModel.MetaDescription = share.Reason;
        viewModel.CanonicalUrl = $"{request.Scheme}://{request.Host}{request.Path}";

        // Shared on purpose, but not for search engines (and never in the sitemap).
        viewModel.Robots = "noindex, follow";
        viewModel.OpenGraphType = "website";
        viewModel.TwitterCard = "summary_large_image";
        viewModel.OpenGraphImageUrl = _urlUtilities.MakeAbsoluteUrl(SeasonCardRoutes.ImagePath(share.ShareId)) ?? string.Empty;
        viewModel.OpenGraphImageSize = (SeasonCardImageRenderer.Width, SeasonCardImageRenderer.Height);
    }

    private void ApplyPublicProfileSeo(MetaTagsViewModel viewModel, CommunityProfile profile)
    {
        var description = ProfileSeo.Description(profile.Identity);
        if (description.Length > 0)
        {
            viewModel.MetaDescription = description;
        }

        viewModel.OpenGraphType = "profile";
        viewModel.TwitterCard = "summary";
        viewModel.OpenGraphImageSize = (ProfileSeo.ShareImageSize, ProfileSeo.ShareImageSize);

        var imageUrl = _urlUtilities.MakeAbsoluteUrl(ProfileSeo.ShareImageUrl(profile.Identity, GetResizedMediaUrl));
        Uri? imageUri = Uri.TryCreate(imageUrl, UriKind.Absolute, out var parsed) ? parsed : null;
        viewModel.OpenGraphImageUrl = imageUri?.ToString() ?? string.Empty;

        if (Uri.TryCreate(viewModel.CanonicalUrl, UriKind.Absolute, out var pageUrl))
        {
            viewModel.AddSchemaMarkup(ProfileSeo.Schema(profile, pageUrl, imageUri).ToHtmlEscapedString());
        }
    }

    private async Task ApplySessionOpenGraphOverridesAsync(MetaTagsViewModel viewModel)
    {
        if (_httpContextAccessor.HttpContext is null)
        {
            return;
        }

        var sessionId = _httpContextAccessor.HttpContext.Request.Query["session"].ToString();
        if (string.IsNullOrEmpty(sessionId))
        {
            return;
        }

        try
        {
            var session = await _sessionizeApiClient.GetSessionByIdAsync(sessionId);
            if (session is null)
            {
                return;
            }

            var speakers = session.Speakers?.Count > 0
                ? $" by {string.Join(", ", session.Speakers.Select(s => s.FullName))}"
                : string.Empty;
            viewModel.MetaTitle = $"{session.Title}{speakers}";

            if (!string.IsNullOrEmpty(session.Description))
            {
                var description = session.Description.Length > 200
                    ? session.Description[..197] + "..."
                    : session.Description;
                viewModel.MetaDescription = description;
            }

            if (!string.IsNullOrEmpty(viewModel.CanonicalUrl))
            {
                var separator = viewModel.CanonicalUrl.Contains('?') ? "&" : "?";
                viewModel.CanonicalUrl = $"{viewModel.CanonicalUrl}{separator}session={sessionId}";
            }
        }
        catch
        {
            // If fetching session fails, just use the default OG tags
        }
    }

    private string? GetCanonicalUrl(ICompositionSeo contentModel)
    {
        if (contentModel is not IPublishedContent content)
        {
            return null;
        }

        return _urlUtilities.GetAbsoluteUrl(content);
    }

    // The signed URL has to come from the generator: the image processor refuses a query string it did not sign.
    private string GetResizedMediaUrl(string mediaUrl, int size) =>
        _imageUrlGenerator.GetImageUrl(new ImageUrlGenerationOptions(mediaUrl)
        {
            Width = size,
            Height = size,
            ImageCropMode = ImageCropMode.Crop,
            Quality = 80,
            FurtherOptions = "format=jpg",
        }) ?? mediaUrl;

    private string GetOpenGraphImageUrl(MediaWithCrops? mediaWithCrops, SocialSettings? socialSettings)
    {
        MediaWithCrops media;
        if (mediaWithCrops is null)
        {
            if (socialSettings?.SiteWideOgImage is null)
            {
                return string.Empty;
            }

            media = socialSettings.SiteWideOgImage;
        }
        else
        {
            media = mediaWithCrops;
        }

        return GetEnsuredOpenGraphImageUrl(media);
    }

    private string GetEnsuredOpenGraphImageUrl(MediaWithCrops mediaWithCrops) =>
        _imageUrlBuilder.GetImageUrl(
            mediaWithCrops,
            "Social",
            mode: UrlMode.Absolute,
            webp: false) ?? string.Empty;

    private void AddBaseSchema(MetaTagsViewModel viewModel, ICompositionSeo contentModel, SocialSettings? socialSettings, IPublishedContent currentPage)
    {
        if (!string.IsNullOrEmpty(contentModel.CustomSchema))
        {
            viewModel.AddSchemaMarkup(contentModel.CustomSchema);
        }

        var articleSchema = _articleSchemaBuilder.Build(currentPage, socialSettings);
        if (articleSchema is not null)
        {
            viewModel.AddSchemaMarkup(articleSchema.ToHtmlEscapedString());
        }
        else
        {
            WebPage? webPageSchema = GetWebPageSchema(viewModel, contentModel, socialSettings);
            if (webPageSchema is not null)
            {
                viewModel.AddSchemaMarkup(webPageSchema.ToHtmlEscapedString());
            }
        }

        var breadcrumbSchema = _breadcrumbSchemaBuilder.Build(currentPage);
        if (breadcrumbSchema is not null)
        {
            viewModel.AddSchemaMarkup(breadcrumbSchema.ToHtmlEscapedString());
        }
    }

    private WebPage? GetWebPageSchema(MetaTagsViewModel viewModel, ICompositionSeo contentModel, SocialSettings? socialSettings)
    {
        var webPageName = GetWebPageName(contentModel);

        if (string.IsNullOrEmpty(webPageName))
        {
            return null;
        }

        var webPage = new WebPage
        {
            Name = new OneOrMany<string>(webPageName),
        };

        if (!string.IsNullOrEmpty(viewModel.MetaDescription))
        {
            webPage.Description = viewModel.MetaDescription;
        }

        if (!string.IsNullOrEmpty(viewModel.CanonicalUrl))
        {
            webPage.Url = new OneOrMany<Uri>(new Uri(viewModel.CanonicalUrl));
        }

        webPage.Publisher = _organizationSchemaBuilder.Build(socialSettings);

        return webPage;
    }

    private void AddPageQuery(MetaTagsViewModel viewModel)
    {
        if (_httpContextAccessor.HttpContext is null)
        {
            return;
        }

        var requestQuery = _httpContextAccessor.HttpContext.Request.Query;
        var pageParam = requestQuery["page"].ToString();

        if (string.IsNullOrEmpty(pageParam))
        {
            return;
        }

        if (int.TryParse(pageParam, out var page) is false)
        {
            return;
        }

        // Preserve every other query parameter (e.g. the search page's "q") across the
        // canonical/prev/next URLs - only the "page" value itself should differ between them.
        var otherQuery = string.Join("&", requestQuery
            .Where(kvp => !string.Equals(kvp.Key, "page", StringComparison.OrdinalIgnoreCase))
            .SelectMany(kvp => kvp.Value.Select(v => $"{Uri.EscapeDataString(kvp.Key)}={Uri.EscapeDataString(v ?? string.Empty)}")));

        string WithPage(int? pageNumber)
        {
            var pagePart = pageNumber.HasValue ? $"page={pageNumber}" : null;
            var queryString = string.Join("&", new[] { otherQuery, pagePart }.Where(p => !string.IsNullOrEmpty(p)));
            return queryString.Length > 0 ? $"{viewModel.CanonicalUrl}?{queryString}" : viewModel.CanonicalUrl;
        }

        var nextPageInt = page + 1;

        if (page > 1)
        {
            var prevPageInt = page - 1;
            var isSecondPage = prevPageInt == 1;
            viewModel.PrevUrl = WithPage(isSecondPage ? null : prevPageInt);
        }

        viewModel.NextUrl = WithPage(nextPageInt);

        viewModel.CanonicalUrl = WithPage(page);
    }
}

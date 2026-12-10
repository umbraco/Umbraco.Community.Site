using Microsoft.AspNetCore.Http;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;

namespace UmbracoCommunity.Web.Utilities;

/// <summary>
/// Utility service for URL operations, particularly converting relative URLs to absolute.
/// </summary>
internal class UrlUtilities
{
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public UrlUtilities(
        IPublishedUrlProvider publishedUrlProvider,
        IHttpContextAccessor httpContextAccessor)
    {
        _publishedUrlProvider = publishedUrlProvider;
        _httpContextAccessor = httpContextAccessor;
    }

    /// <summary>
    /// Gets the absolute URL for published content.
    /// </summary>
    public string? GetAbsoluteUrl(IPublishedContent content)
    {
        var relativeUrl = content.Url(_publishedUrlProvider, null, UrlMode.Relative);
        return MakeAbsoluteUrl(relativeUrl);
    }

    /// <summary>
    /// Converts a relative URL to an absolute URL using the current request's scheme and host.
    /// Returns the URL unchanged if it's already an absolute http or https URL. A path starting with "/" is always
    /// relative to the site (on Linux and macOS .NET would otherwise read "/path" as an absolute file:// URI), and a
    /// protocol-relative "//host/path" gets the request's scheme.
    /// Returns null if the URL is empty, there's no HTTP context, or it is an absolute URL of another kind
    /// (file:, data:, javascript: ...), which can't be made into a web address.
    /// </summary>
    public string? MakeAbsoluteUrl(string? relativeUrl)
    {
        if (string.IsNullOrEmpty(relativeUrl))
        {
            return null;
        }

        if (!relativeUrl.StartsWith('/') && Uri.TryCreate(relativeUrl, UriKind.Absolute, out var absolute))
        {
            return absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps ? relativeUrl : null;
        }

        var baseUri = GetCurrentBaseUri();
        if (baseUri is null || !Uri.TryCreate(relativeUrl, UriKind.Relative, out var relative))
        {
            return null;
        }

        return new Uri(baseUri, relative).ToString();
    }

    /// <summary>
    /// Gets the base URI from the current HTTP request (scheme + host).
    /// Returns null if there's no HTTP context.
    /// </summary>
    public Uri? GetCurrentBaseUri()
    {
        if (_httpContextAccessor.HttpContext is null)
        {
            return null;
        }

        var request = _httpContextAccessor.HttpContext.Request;
        return new Uri($"{request.Scheme}://{request.Host}");
    }
}

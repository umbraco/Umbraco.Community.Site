using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// What a tenant's settings say about listing profiles, read from the request's root (see <see cref="From"/>), so
/// <see cref="VisibleProfilesService"/> can be used and tested without content.
/// </summary>
/// <param name="ShowsEnrichedSections">The tenant's Settings node has <c>showEnrichedProfileSections</c> on.</param>
/// <param name="ProfilePageUrl">The tenant's <see cref="CommunityProfilePage"/> URL (relative, ending in a slash), null when it has none.</param>
/// <param name="SignInEnabled">The tenant's Settings node has <c>enableMemberSignIn</c> on.</param>
public sealed record ProfileTenant(bool ShowsEnrichedSections, string? ProfilePageUrl, bool SignInEnabled)
{
    /// <summary>Profiles are listed only when the tenant shows the profile sections to everyone and has a profile page.</summary>
    public bool ListsProfiles => ShowsEnrichedSections && !string.IsNullOrEmpty(ProfilePageUrl);

    /// <summary>The address of a profile on this tenant, or null when it has no profile page.</summary>
    public string? ProfileUrl(string slug) =>
        string.IsNullOrEmpty(ProfilePageUrl)
            ? null
            : ProfilePageUrl.TrimEnd('/') + "/" + Uri.EscapeDataString(slug) + "/";

    public static ProfileTenant From(IPublishedContent root, IPublishedUrlProvider publishedUrlProvider)
    {
        var settings = root.GetSiteSettings();
        var profilePage = root.GetSingletonPage<CommunityProfilePage>();
        return new ProfileTenant(
            settings?.ShowEnrichedProfileSections == true,
            profilePage?.Url(publishedUrlProvider),
            settings?.EnableMemberSignIn == true);
    }
}

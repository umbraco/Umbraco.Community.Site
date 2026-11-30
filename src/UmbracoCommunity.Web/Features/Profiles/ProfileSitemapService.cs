using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Models.PublishedModels;
using UmbracoCommunity.Web.Models.ServiceModels;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// The sitemap entries for the profiles of one tenant. There are none until the tenant's Settings node has
/// <c>showEnrichedProfileSections</c> switched on, the same switch that opens the profile sections to everyone. While
/// member sign-in is off, only Early access members' profiles are listed: the others are 404s (see <see cref="MemberAreaAccess"/>).
/// </summary>
public sealed class ProfileSitemapService(
    MemberProfileStore store,
    IPublishedUrlProvider publishedUrlProvider,
    MemberAreaAccess memberAreaAccess)
{
    public async Task<IReadOnlyList<SitemapElement>> GetEntriesAsync(IPublishedContent root, CancellationToken cancellationToken = default)
    {
        if (root.GetSiteSettings()?.ShowEnrichedProfileSections != true)
        {
            return [];
        }

        var profilePage = root.GetSingletonPage<CommunityProfilePage>();
        if (profilePage is null)
        {
            return [];
        }

        var pageUrl = profilePage.Url(publishedUrlProvider, mode: UrlMode.Absolute);
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var baseUri))
        {
            return [];
        }

        var profiles = await store.ListVisibleAsync(cancellationToken);
        if (root.GetSiteSettings()?.EnableMemberSignIn != true)
        {
            var open = new List<(string Slug, string Handle, DateTime UpdatedUtc)>();
            foreach (var profile in profiles)
            {
                if (await memberAreaAccess.IsOpenForMemberAsync(profile.Handle))
                {
                    open.Add(profile);
                }
            }

            profiles = open;
        }

        return [.. profiles.Select(p => new SitemapElement
        {
            Url = new Uri(baseUri, Uri.EscapeDataString(p.Slug) + "/"),
            LastModified = p.UpdatedUtc,
        })];
    }
}

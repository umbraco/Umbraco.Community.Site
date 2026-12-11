using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.ProfileDirectory;
using UmbracoCommunity.Web.Models.Pages;

namespace UmbracoCommunity.Web.ViewModelBuilders.Pages;

/// <summary>Builds the profile directory page for the request's tenant (see <see cref="ProfileDirectoryService"/>).</summary>
public sealed class CommunityDirectoryPageViewModelBuilder(
    ProfileDirectoryService directoryService,
    IPublishedUrlProvider publishedUrlProvider)
{
    public async Task<CommunityDirectoryPageViewModel> BuildAsync(
        IPublishedContent currentPage,
        ProfileDirectoryQuery query,
        string basePath,
        CancellationToken cancellationToken = default)
    {
        var root = currentPage.Root() ?? currentPage;
        var tenant = ProfileTenant.From(root, publishedUrlProvider);

        return new CommunityDirectoryPageViewModel(currentPage)
        {
            Title = currentPage.Name ?? string.Empty,
            Query = query,
            Results = await directoryService.GetPageAsync(tenant, query, cancellationToken),
            BasePath = basePath,
            ListsProfiles = tenant.ListsProfiles,
        };
    }
}

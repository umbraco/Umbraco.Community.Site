using Umbraco.Cms.Core.Models.PublishedContent;
using UmbracoCommunity.Web.Features.Profiles.ProfileDirectory;

namespace UmbracoCommunity.Web.Models.Pages;

public class CommunityDirectoryPageViewModel(IPublishedContent currentPage) : PageViewModelBase(currentPage)
{
    public string Title { get; init; } = string.Empty;

    public ProfileDirectoryQuery Query { get; init; } = ProfileDirectoryQuery.Parse(null, null, null);

    public ProfileDirectoryPage Results { get; init; } = new([], 0, 1, 1);

    /// <summary>The page's own path, for the search form and the page links.</summary>
    public string BasePath { get; init; } = "/";

    /// <summary>False until the tenant shows profiles to everyone; the page then says there's nothing to show yet.</summary>
    public bool ListsProfiles { get; init; }

    public string PageUrl(int page)
    {
        var query = Query.QueryString(page);
        return query.Length > 0 ? $"{BasePath}?{query}" : BasePath;
    }
}

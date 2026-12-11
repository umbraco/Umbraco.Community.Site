using Umbraco.Cms.Core.Models.PublishedContent;
using UmbracoCommunity.Web.Features.Profiles.Search;

namespace UmbracoCommunity.Web.Models.Pages;

public class SearchPageViewModel(IPublishedContent currentPage) : PageViewModelBase(currentPage)
{
    public string Query { get; set; } = string.Empty;

    public IReadOnlyList<SearchResultItem> Results { get; set; } = Array.Empty<SearchResultItem>();

    /// <summary>Page results (content, blog posts, documentation): counted and paged.</summary>
    public int TotalResults { get; set; }

    /// <summary>Community profiles whose names match, shown as a "People" group above the results on page 1 only; not counted in <see cref="TotalResults"/>.</summary>
    public IReadOnlyList<ProfileSearchResult> People { get; set; } = Array.Empty<ProfileSearchResult>();

    /// <summary>Everything the search found, people included: what decides "no results" and the suggestions.</summary>
    public int TotalFound => TotalResults + People.Count;

    public IReadOnlyList<IPublishedContent> Suggestions { get; set; } = Array.Empty<IPublishedContent>();

    public IReadOnlyList<IPublishedContent> RelatedResults { get; set; } = Array.Empty<IPublishedContent>();

    public int PageSize { get; set; } = 10;

    public int CurrentPage { get; set; } = 1;

    public string BasePath { get; set; } = "/";

    public bool HasQuery => !string.IsNullOrWhiteSpace(Query);

    public int TotalPages => PageSize > 0 ? (int)Math.Ceiling(TotalResults / (double)PageSize) : 0;

    public bool HasPreviousPage => CurrentPage > 1;

    public bool HasNextPage => CurrentPage < TotalPages;

    public string GetPageUrl(int page)
        => $"{BasePath}?q={Uri.EscapeDataString(Query)}&page={page}";
}

public sealed class SearchResultItem
{
    public required string Name { get; init; }

    public required string Url { get; init; }

    public Guid? ContentKey { get; init; }

    public string? Description { get; init; }

    public string? ContentTypeAlias { get; init; }

    public bool IsExternal { get; init; }
}

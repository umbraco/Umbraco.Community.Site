using Examine;
using Examine.Search;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Text.RegularExpressions;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Search.Provider.Examine.Services;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Abstract.Services;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Models.Pages;
using UmbracoCommunity.Web.Models.PublishedModels;
using UmbracoCommunity.Web.Services.Documentation.Search;

namespace UmbracoCommunity.Web.Services;

internal sealed class SearchService : ISearchService
{
    private const int ExcerptMaxChars = 200;
    private const int MaxIndexFetch = 500;
    private const string IndexAlias = Umbraco.Cms.Core.Constants.Search.IndexAliases.PublishedContent;

    // Scope the query to author-content fields so system metadata doesn't surface as hits.
    // Block editors index their text already extracted, one value per block property, with
    // headings inside blocks in the lower-relevance r2/r3 fields.
    private static readonly string MetaDescriptionField = PublishedContentIndexFields.Field("metaDescription");
    private static readonly string TeaserField = PublishedContentIndexFields.Field("teaser");
    private static readonly string ContentBlocksField = PublishedContentIndexFields.Field("contentBlocks");
    private static readonly string[] SearchFields =
    [
        PublishedContentIndexFields.Name,
        PublishedContentIndexFields.Field("metaTitle"),
        MetaDescriptionField,
        TeaserField,
        PublishedContentIndexFields.Field("bannerContent"),
        ContentBlocksField,
        PublishedContentIndexFields.Field("contentBlocks", PublishedContentIndexFields.TextsR2),
        PublishedContentIndexFields.Field("contentBlocks", PublishedContentIndexFields.TextsR3),
    ];
    private static readonly string[] CommunitySearchFields =
    {
        CommunityBlogsSearchIndexer.FieldTitle,
        CommunityBlogsSearchIndexer.FieldExcerpt,
        CommunityBlogsSearchIndexer.FieldAuthor,
        CommunityBlogsSearchIndexer.FieldSource,
    };
    private static readonly string[] DocumentationSearchFields =
    {
        DocumentationIndexFields.Title,
        DocumentationIndexFields.Tags,
        DocumentationIndexFields.Excerpt,
        DocumentationIndexFields.Body,
    };
    private static readonly string[] ContentFuzzyFields = [PublishedContentIndexFields.Name, PublishedContentIndexFields.Field("metaTitle")];
    private static readonly string[] CommunityFuzzyFields = [CommunityBlogsSearchIndexer.FieldTitle];
    private static readonly string[] DocumentationFuzzyFields = [DocumentationIndexFields.Title, DocumentationIndexFields.Tags];
    private const string DocumentationCategory = "documentation";
    private static readonly Regex HtmlTagRegex = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    private readonly IExamineManager _examineManager;
    private readonly IActiveIndexManager _activeIndexManager;
    private readonly IUmbracoContextAccessor _umbracoContextAccessor;
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly ICommunityBlogsService _communityBlogsService;
    private readonly ILogger<SearchService> _logger;

    public SearchService(
        IExamineManager examineManager,
        IActiveIndexManager activeIndexManager,
        IUmbracoContextAccessor umbracoContextAccessor,
        IPublishedUrlProvider publishedUrlProvider,
        ICommunityBlogsService communityBlogsService,
        ILogger<SearchService> logger)
    {
        _examineManager = examineManager;
        _activeIndexManager = activeIndexManager;
        _umbracoContextAccessor = umbracoContextAccessor;
        _publishedUrlProvider = publishedUrlProvider;
        _communityBlogsService = communityBlogsService;
        _logger = logger;
    }

    public Task<(IReadOnlyList<SearchResultItem> Results, int Total)> SearchAsync(
        IPublishedContent currentPage,
        string query,
        int skip,
        int take,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query) || take <= 0)
        {
            return Task.FromResult<(IReadOnlyList<SearchResultItem>, int)>((Array.Empty<SearchResultItem>(), 0));
        }

        if (skip < 0) skip = 0;

        // With zero-downtime indexing the alias maps to one of two physical indexes (_a/_b).
        var indexName = _activeIndexManager.ResolveActiveIndexName(IndexAlias);
        if (!_examineManager.TryGetIndex(indexName, out var index))
        {
            _logger.LogWarning("Search: Examine index '{Index}' not found", indexName);
            return Task.FromResult<(IReadOnlyList<SearchResultItem>, int)>((Array.Empty<SearchResultItem>(), 0));
        }

        if (!_umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext) || umbracoContext.Content is null)
        {
            return Task.FromResult<(IReadOnlyList<SearchResultItem>, int)>((Array.Empty<SearchResultItem>(), 0));
        }

        var tenantRootId = currentPage.Root().Id;

        ISearchResults? searchResults;
        try
        {
            // The index only holds documents, so no category is needed. Fetch up to MaxIndexFetch and
            // apply protection, tenant, current-page and searchability filtering in memory so
            // pagination totals stay accurate after filtering.
            searchResults = Match(index.Searcher.CreateQuery(), query, SearchFields, PublishedContentIndexFields.Name, ContentFuzzyFields)
                .Execute(QueryOptions.SkipTake(0, MaxIndexFetch));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Search: Examine query failed for '{Query}'", query);
            return Task.FromResult<(IReadOnlyList<SearchResultItem>, int)>((Array.Empty<SearchResultItem>(), 0));
        }

        // Filter content hits and map each passing one to its result item in a single pass.
        // Map every filtered content hit (not just the page slice) so the combined,
        // score-ordered set can be paginated once across both sources.
        var combined = new List<(double Score, SearchResultItem Item)>();
        foreach (var result in searchResults)
        {
            // Unlike the old ExternalIndex, this index also holds member-protected pages. Search is
            // anonymous, so only public pages are returned (checked in code rather than in the query).
            if (!PublishedContentIndexFields.IsPublic(result.GetValues(PublishedContentIndexFields.Protection))) continue;

            // result.Id is not a node id here (it can carry a culture suffix), so resolve by the stored key.
            if (!Guid.TryParse(result.GetValues(PublishedContentIndexFields.Key).FirstOrDefault(), out var key)) continue;

            var content = umbracoContext.Content.GetById(key);
            if (content is null) continue;
            if (content.Root().Id != tenantRootId) continue;
            if (content.Id == currentPage.Id) continue;
            // Also drops nodes without a template. Checked in code because nodes without the
            // page-config composition have no hideFromSearch field to query.
            if (!content.IsSearchable()) continue;

            combined.Add((result.Score, new SearchResultItem
            {
                Name = content.Name ?? string.Empty,
                Url = content.Url(_publishedUrlProvider),
                ContentKey = content.Key,
                Description =
                    BuildExcerpt(result.GetValues(MetaDescriptionField).FirstOrDefault())
                    ?? BuildExcerpt(result.GetValues(TeaserField).FirstOrDefault())
                    ?? BuildExcerpt(PublishedContentIndexFields.FirstProse(result.GetValues(ContentBlocksField))),
                ContentTypeAlias = content.ContentType.Alias,
                IsExternal = false,
            }));
        }

        // Community blog posts are external and only searched on the Community site (root `Home`), not
        // Codegarden. Posts on a host in CommunityBlogs:ExcludedListingHosts (the aggregator also picks up
        // the site's own blog RSS) are already content hits above, so they're dropped to avoid duplicates.
        // Posts suppressed in the Blog Announcements dashboard are dropped too (by the ValueSet id, which is
        // the post id), so suppressing takes effect without rebuilding the index.
        // Filtered in memory before the combined set is counted/paged, so totals stay accurate. A missing
        // index is not an error — it just contributes nothing.
        if (currentPage.Root() is Home
            && _examineManager.TryGetIndex(CommunityBlogsSearchIndexer.IndexName, out var communityIndex))
        {
            try
            {
                // MaxIndexFetch is a generous safety cap here: the community feed is expected
                // to stay well under it (~60 posts), so this fetches the whole index in practice.
                var communityResults = Match(communityIndex.Searcher.CreateQuery(), query, CommunitySearchFields, CommunityBlogsSearchIndexer.FieldTitle, CommunityFuzzyFields)
                    .Execute(QueryOptions.SkipTake(0, MaxIndexFetch));

                foreach (var result in communityResults)
                {
                    var url = result.GetValues(CommunityBlogsSearchIndexer.FieldUrl).FirstOrDefault();
                    var title = result.GetValues(CommunityBlogsSearchIndexer.FieldTitle).FirstOrDefault();
                    if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(title)) continue;
                    if (_communityBlogsService.IsExcludedFromListings(url)) continue;
                    if (_communityBlogsService.IsSuppressed(result.Id)) continue;

                    combined.Add((result.Score, new SearchResultItem
                    {
                        Name = title,
                        Url = url,
                        Description = BuildExcerpt(result.GetValues(CommunityBlogsSearchIndexer.FieldExcerpt).FirstOrDefault()),
                        ContentTypeAlias = CommunityBlogsSearchIndexer.Category,
                        IsExternal = true,
                    }));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Search: community blogs query failed for '{Query}'", query);
            }
        }

        // Documentation articles (primers/tutorials) live in their own Lucene index, built from
        // markdown rather than Umbraco content — see DocumentationService. They're tenant-scoped
        // through the single per-tenant Documentation node's URL, same as DocumentationContentFinder.
        // A missing index or an unresolvable Documentation node just contributes nothing.
        if (_examineManager.TryGetIndex(DocumentationLuceneIndex.IndexName, out var docsIndex))
        {
            try
            {
                var docsRoot = currentPage.Root().DescendantsOrSelf<Models.PublishedModels.Documentation>().FirstOrDefault();
                if (docsRoot is not null)
                {
                    var docsBaseUrl = docsRoot.Url(_publishedUrlProvider).TrimEnd('/');
                    var docsResults = Match(docsIndex.Searcher.CreateQuery(), query, DocumentationSearchFields, DocumentationIndexFields.Title, DocumentationFuzzyFields)
                        .Execute(QueryOptions.SkipTake(0, MaxIndexFetch));

                    foreach (var result in docsResults)
                    {
                        var title = result.GetValues(DocumentationIndexFields.Title).FirstOrDefault();
                        var articlePath = result.GetValues(DocumentationIndexFields.ArticlePath).FirstOrDefault();
                        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(articlePath)) continue;

                        combined.Add((result.Score, new SearchResultItem
                        {
                            Name = title,
                            Url = $"{docsBaseUrl}/{articlePath}",
                            Description = BuildExcerpt(result.GetValues(DocumentationIndexFields.Excerpt).FirstOrDefault()),
                            ContentTypeAlias = DocumentationCategory,
                            IsExternal = false,
                        }));
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Search: documentation query failed for '{Query}'", query);
            }
        }

        // Merge content + community + documentation hits by raw Lucene score. Note: scores from different
        // indexes are not strictly comparable (different IDF/field norms/doc counts), so the
        // interleave is approximate by design — acceptable for this feed's size.
        var ordered = combined
            .OrderByDescending(x => x.Score)
            .ToList();

        var total = ordered.Count;
        var items = ordered.Skip(skip).Take(take).Select(x => x.Item).ToList();

        return Task.FromResult<(IReadOnlyList<SearchResultItem>, int)>((items, total));
    }

    internal static IBooleanOperation Match(IQuery examineQuery, string query, string[] fields, string titleField, string[] fuzzyFields)
    {
        var lucene = SearchQueryBuilder.Build(query, fields, titleField, fuzzyFields);
        return lucene is null ? examineQuery.ManagedQuery(query, fields) : examineQuery.NativeQuery(lucene);
    }

    private static string? BuildExcerpt(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = WebUtility.HtmlDecode(HtmlTagRegex.Replace(raw, " "));
        text = WhitespaceRegex.Replace(text, " ").Trim();
        if (text.Length == 0) return null;
        if (text.Length <= ExcerptMaxChars) return text;
        return text[..ExcerptMaxChars].TrimEnd() + "…";
    }
}

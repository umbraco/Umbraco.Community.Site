using Examine;
using Examine.Lucene;
using Examine.Lucene.Analyzers;
using Examine.Search;
using Microsoft.Extensions.Options;
using UmbracoCommunity.Web.Services;

namespace UmbracoCommunity.Web.Features.Profiles.Search;

/// <summary>
/// The site search's index of community profiles: one entry per profile <see cref="CommunityProfilesIndexer"/> found
/// visible and listed in the directory, keyed by the member key, holding only the name. It only finds candidates: the
/// site search checks every hit against <see cref="VisibleProfilesService"/> and renders it from the database, so a
/// profile that is hidden, closed or deleted is never shown, even while its entry is still here.
/// </summary>
public static class CommunityProfilesIndex
{
    public const string IndexName = "CommunityProfilesIndex";
    public const string Category = "communityProfile";

    /// <summary>The profile's name, the only field: no handle, address, headline, email or activity is indexed.</summary>
    public const string FieldName = "name";

    private static readonly string[] SearchFields = [FieldName];

    public static ValueSet BuildValueSet(VisibleProfile profile) =>
        new(profile.MemberKey.ToString(), Category, new Dictionary<string, IEnumerable<object>>
        {
            [FieldName] = [profile.Name],
        });

    /// <summary>The profiles that belong in the index: visible ones whose members are listed in the directory.</summary>
    public static IEnumerable<ValueSet> BuildValueSets(IEnumerable<VisibleProfile> profiles) =>
        profiles.Where(p => p.IsListedInDirectory).Select(BuildValueSet);

    /// <summary>
    /// The member keys whose names match <paramref name="query"/>, best match first, using the site search's matching
    /// (accents folded, word roots, small typos; the raw query never reaches Lucene).
    /// </summary>
    public static IReadOnlyList<Guid> FindMemberKeys(ISearcher searcher, string query, int max)
    {
        var results = SearchService.Match(searcher.CreateQuery(Category), query, SearchFields, FieldName, SearchFields)
            .Execute(QueryOptions.SkipTake(0, max));

        var keys = new List<Guid>();
        foreach (var result in results.OrderByDescending(r => r.Score))
        {
            if (Guid.TryParse(result.Id, out var key))
            {
                keys.Add(key);
            }
        }

        return keys;
    }
}

/// <summary>The profile index's fields, with an analyzer that folds accents so "jose" finds "José".</summary>
public sealed class ConfigureCommunityProfilesIndexOptions : IConfigureNamedOptions<LuceneDirectoryIndexOptions>
{
    public void Configure(string? name, LuceneDirectoryIndexOptions options)
    {
        if (!string.Equals(name, CommunityProfilesIndex.IndexName, StringComparison.Ordinal))
        {
            return;
        }

        options.Analyzer = new CultureInvariantStandardAnalyzer();
        options.FieldDefinitions = new FieldDefinitionCollection(
            new FieldDefinition(CommunityProfilesIndex.FieldName, FieldDefinitionTypes.FullText));
    }

    public void Configure(LuceneDirectoryIndexOptions options) => Configure(string.Empty, options);
}

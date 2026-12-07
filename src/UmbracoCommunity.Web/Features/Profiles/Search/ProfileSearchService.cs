using Examine;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Features.Profiles.Search;

/// <summary>
/// Finds community profiles by name for the site search's "People" group. Only on the Community site (root
/// <see cref="Home"/>, as for community blog posts) and only profiles <see cref="VisibleProfilesService"/> lists there
/// whose members are listed in the directory. The index finds candidates; the database decides who is shown, and the
/// result is rendered from it.
/// </summary>
public sealed class ProfileSearchService(
    IExamineManager examineManager,
    IPublishedUrlProvider publishedUrlProvider,
    VisibleProfilesService visibleProfiles,
    ProfileAvatarUrlResolver avatarUrlResolver,
    ILogger<ProfileSearchService> logger)
{
    public const int AvatarSize = ProfileAvatarUrlResolver.SmallSize;

    /// <summary>Candidates fetched from the index, so that a few hidden profiles among the best matches don't leave the group short.</summary>
    private const int MaxCandidates = 50;

    public async Task<IReadOnlyList<ProfileSearchResult>> SearchAsync(
        IPublishedContent currentPage,
        string query,
        int max,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query) || max <= 0)
        {
            return [];
        }

        var root = currentPage.Root();
        return await SearchAsync(root is Home, ProfileTenant.From(root, publishedUrlProvider), query, max, cancellationToken);
    }

    /// <summary>The search itself, for a site (<paramref name="isCommunitySite"/>: its root is <see cref="Home"/>) and its tenant rules.</summary>
    internal async Task<IReadOnlyList<ProfileSearchResult>> SearchAsync(
        bool isCommunitySite,
        ProfileTenant tenant,
        string query,
        int max,
        CancellationToken cancellationToken)
    {
        if (!isCommunitySite || string.IsNullOrWhiteSpace(query) || max <= 0 || !tenant.ListsProfiles
            || !examineManager.TryGetIndex(CommunityProfilesIndex.IndexName, out var index))
        {
            return [];
        }

        IReadOnlyList<Guid> keys;
        try
        {
            keys = CommunityProfilesIndex.FindMemberKeys(index.Searcher, query, MaxCandidates);
        }
        catch (Exception ex)
        {
            // Logged so odd or hostile queries can be spotted and filtered. Line breaks are removed and the
            // length capped so a query can't forge or flood log entries.
            logger.LogWarning(ex, "Search: community profiles query failed for '{Query}'", ForLog(query));
            return [];
        }

        if (keys.Count == 0)
        {
            return [];
        }

        var visible = (await visibleProfiles.ListByMemberKeysAsync(tenant, keys, cancellationToken))
            .Where(p => p.IsListedInDirectory)
            .ToDictionary(p => p.MemberKey);

        return [.. keys
            .Where(visible.ContainsKey)
            .Take(max)
            .Select(key => visible[key])
            .Select(p => new ProfileSearchResult(
                p.Name,
                p.Headline,
                avatarUrlResolver.Resolve(p.AvatarMediaKey, p.Handle, AvatarSize),
                tenant.ProfileUrl(p.Slug) ?? string.Empty))];
    }

    /// <summary>The query on one line and at most 200 characters, for the log.</summary>
    internal static string ForLog(string query)
    {
        var oneLine = query.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        return oneLine.Length <= 200 ? oneLine : oneLine[..200] + "…";
    }
}

/// <summary>A person in the site search's "People" group.</summary>
public sealed record ProfileSearchResult(string Name, string? Headline, string AvatarUrl, string ProfileUrl);

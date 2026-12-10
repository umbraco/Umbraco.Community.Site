using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Services.Navigation;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>A profile the rich text editor's profile picker offers.</summary>
/// <param name="Name">The name the profile shows.</param>
/// <param name="Headline">The member's own headline, null when they have none.</param>
/// <param name="AvatarUrl">The profile photo, small.</param>
public sealed record RichTextProfilePickerProfile(Guid MemberKey, string Name, string? Headline, string AvatarUrl);

/// <summary>What the picker shows for a page: whether its site shows profiles at all, and the matching ones.</summary>
public sealed record RichTextProfilePickerResults(bool ListsProfiles, IReadOnlyList<RichTextProfilePickerProfile> Profiles);

/// <summary>
/// Backs the rich text editor's <em>Link to community profile</em> picker: the profiles an editor may link to from a
/// page, by the same rule the page uses to render the links (<see cref="RichTextProfileLinkResolver"/>): visible on the
/// page's site and listed in the directory.
/// </summary>
public sealed class RichTextProfilePickerService(
    VisibleProfilesService visibleProfilesService,
    ProfileAvatarUrlResolver avatarUrlResolver,
    IDocumentNavigationQueryService navigation,
    IPublishedContentCache contentCache,
    IPublishedUrlProvider publishedUrlProvider)
{
    /// <summary>The most profiles one search returns.</summary>
    public const int MaxResults = 20;

    /// <summary>The photo size in the picker: about twice its size in the list, for sharp screens.</summary>
    public const int AvatarSize = 80;

    /// <summary>
    /// The site of the page with key <paramref name="contentKey"/> (its root), or null when there's no such page or its
    /// root isn't published, as then there's no site to show profiles on.
    /// </summary>
    public async Task<ProfileTenant?> TenantForAsync(Guid contentKey)
    {
        var rootKey = navigation.TryGetAncestorsKeys(contentKey, out var ancestors) && ancestors.LastOrDefault() is { } top && top != Guid.Empty
            ? top
            : contentKey;

        return await contentCache.GetByIdAsync(rootKey) is { } root
            ? ProfileTenant.From(root, publishedUrlProvider)
            : null;
    }

    /// <summary>The profiles on <paramref name="tenant"/> matching <paramref name="query"/>, by name; none for an empty query.</summary>
    public async Task<RichTextProfilePickerResults> SearchAsync(ProfileTenant? tenant, string? query, CancellationToken cancellationToken = default)
    {
        if (tenant is not { ListsProfiles: true })
        {
            return new RichTextProfilePickerResults(false, []);
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return new RichTextProfilePickerResults(true, []);
        }

        var profiles = await visibleProfilesService.ListAsync(tenant, query, cancellationToken);
        return new RichTextProfilePickerResults(true, [.. profiles.Where(p => p.IsListedInDirectory).Take(MaxResults).Select(ToPickerProfile)]);
    }

    /// <summary>The profile of <paramref name="memberKey"/>, if it may be linked to on <paramref name="tenant"/>.</summary>
    public async Task<RichTextProfilePickerProfile?> GetAsync(ProfileTenant? tenant, Guid memberKey, CancellationToken cancellationToken = default)
    {
        if (tenant is not { ListsProfiles: true })
        {
            return null;
        }

        var profiles = await visibleProfilesService.ListByMemberKeysAsync(tenant, [memberKey], cancellationToken);
        return profiles.FirstOrDefault(p => p.IsListedInDirectory) is { } profile ? ToPickerProfile(profile) : null;
    }

    private RichTextProfilePickerProfile ToPickerProfile(VisibleProfile profile) =>
        new(profile.MemberKey, profile.Name, profile.Headline, avatarUrlResolver.Resolve(profile.AvatarMediaKey, profile.Handle, AvatarSize));
}

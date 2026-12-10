using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Web;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>
/// Which members a rich text profile link may point to on the current request's tenant, and where (see
/// <see cref="RichTextProfileLinks"/>). Scoped: one per request, remembering what it has looked up, so a page with
/// several rich text fields naming the same people asks the database once per person.
/// </summary>
/// <remarks>
/// A member qualifies when <see cref="VisibleProfilesService"/> lists their profile on the tenant (so it lists profiles,
/// the profile is shown, and the member area is open to them) and they haven't opted out of the directory. The tenant
/// is the root of the page being rendered; without one (a request that isn't for a page) nobody qualifies.
/// </remarks>
public sealed class RichTextProfileLinkResolver(
    IUmbracoContextAccessor umbracoContextAccessor,
    IPublishedUrlProvider publishedUrlProvider,
    VisibleProfilesService visibleProfilesService,
    ProfileAvatarUrlResolver avatarUrlResolver,
    IMvpDataService mvpDataService)
{
    private readonly Dictionary<Guid, RichTextProfileLinkTarget?> _looked = [];
    private ProfileTenant? _tenant;
    private bool _tenantResolved;

    /// <summary>The targets of those of <paramref name="memberKeys"/> that may be linked.</summary>
    public IReadOnlyDictionary<Guid, RichTextProfileLinkTarget> Resolve(IReadOnlyCollection<Guid> memberKeys)
    {
        var missing = memberKeys.Where(key => !_looked.ContainsKey(key)).ToList();
        if (missing.Count > 0)
        {
            var targets = new Dictionary<Guid, RichTextProfileLinkTarget>();
            if (Tenant() is { } tenant)
            {
                // Rich text is converted synchronously (IPropertyValueConverter has no async method), as Umbraco's own
                // converter does for blocks in rich text. Pages run without a synchronisation context, so this can't deadlock.
                var found = visibleProfilesService.ListByMemberKeysAsync(tenant, missing).GetAwaiter().GetResult();
                // MVP years as the directory gets them: the list in the repo only (asking the content platform costs a
                // request per person).
                var listedYears = mvpDataService.GetAll();
                targets = Targets(
                    tenant,
                    found,
                    (profile, size) => avatarUrlResolver.Resolve(profile.AvatarMediaKey, profile.Handle, size),
                    profile => ProfileMvp.Resolve(profile.Handle, null, listedYears));
            }

            foreach (var key in missing)
            {
                _looked[key] = targets.GetValueOrDefault(key);
            }
        }

        var result = new Dictionary<Guid, RichTextProfileLinkTarget>();
        foreach (var key in memberKeys)
        {
            if (_looked.GetValueOrDefault(key) is { } target)
            {
                result[key] = target;
            }
        }

        return result;
    }

    /// <summary>The targets of <paramref name="profiles"/> (visible on <paramref name="tenant"/>) that are listed in the directory.</summary>
    internal static Dictionary<Guid, RichTextProfileLinkTarget> Targets(
        ProfileTenant tenant,
        IEnumerable<VisibleProfile> profiles,
        Func<VisibleProfile, int, string> avatarUrl,
        Func<VisibleProfile, (IReadOnlyList<int> Years, bool IsCurrent)> mvp)
    {
        var targets = new Dictionary<Guid, RichTextProfileLinkTarget>();
        foreach (var profile in profiles)
        {
            if (!profile.IsListedInDirectory || tenant.ProfileUrl(profile.Slug) is not { } url)
            {
                continue;
            }

            var (mvpYears, isCurrentMvp) = mvp(profile);
            targets[profile.MemberKey] = new RichTextProfileLinkTarget(
                url,
                avatarUrl(profile, RichTextProfileLinks.AvatarSize),
                new RichTextProfileCard(
                    profile.Name,
                    profile.Headline,
                    avatarUrl(profile, ProfileAvatarUrlResolver.SmallSize),
                    mvpYears,
                    isCurrentMvp));
        }

        return targets;
    }

    private ProfileTenant? Tenant()
    {
        if (!_tenantResolved)
        {
            _tenantResolved = true;
            if (umbracoContextAccessor.TryGetUmbracoContext(out var umbracoContext)
                && umbracoContext.PublishedRequest?.PublishedContent is { } page)
            {
                _tenant = ProfileTenant.From(page.Root() ?? page, publishedUrlProvider);
            }
        }

        return _tenant;
    }
}

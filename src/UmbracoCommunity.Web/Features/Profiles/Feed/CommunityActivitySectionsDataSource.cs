using Microsoft.EntityFrameworkCore;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Community.Contentment.DataEditors;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles.Feed;

/// <summary>
/// A Contentment data source listing the sections the Community activity block can show: the ones that have items in
/// the <c>ProfileFeedItems</c> table (<see cref="ProfileFeedStore.ListSections"/>), labelled as on the profile page, in
/// the profile page's order. Used by the <i>Checkbox list - community activity sections</i> data type behind the block's
/// <c>includedSections</c>, so editors can pick what to show (all but blog posts on a page that already lists them, say). A section that has no
/// items yet isn't offered; one ticked earlier that has since gone is simply ignored.
/// </summary>
public sealed class CommunityActivitySectionsDataSource(IDbContextFactory<MemberProfilesDbContext> contextFactory)
    : IContentmentDataSource
{
    public string Name => "Community activity sections";

    public string Description => "The sections that have items in the community activity feed.";

    public string Icon => "icon-activity";

    public string Group => "Umbraco Community";

    public IEnumerable<ContentmentConfigurationField> Fields => [];

    public Dictionary<string, object> DefaultValues => [];

    public OverlaySize OverlaySize => OverlaySize.Small;

    public IEnumerable<DataListItem> GetItems(Dictionary<string, object> config) =>
        Items(new ProfileFeedStore(contextFactory).ListSections());

    /// <summary>One item per section, in the profile page's order (<see cref="PlatformActivityGroups.All"/>), unknown ones last.</summary>
    public static IEnumerable<DataListItem> Items(IEnumerable<string> sections) =>
        sections
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => Order(s))
            .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
            .Select(s => new DataListItem { Name = ProfileDisplay.SectionLabel(s), Value = s });

    private static int Order(string section)
    {
        var index = PlatformActivityGroups.All.ToList().FindIndex(g => string.Equals(g, section, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }
}

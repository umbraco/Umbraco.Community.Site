using System.Diagnostics.CodeAnalysis;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// What makes up the "Highlights" view of a member's timeline (the view with no type picked, see
/// <see cref="ProfileTimeline.IsShown"/>), which the member can choose on the account page's Timeline panel.
/// <para>
/// By default (no choice stored) the highlights are everything except routine package releases and GitHub issues
/// (<see cref="ProfileTimelineEntry.IsOutsideHighlights"/>). A member can instead tick the sections they want. The keys
/// are the activity sections (<see cref="PlatformActivityGroups.All"/>) plus <see cref="PackageHighlightReleases"/>,
/// so packages come in two steps: <see cref="PackageHighlightReleases"/> brings in a package's first and major releases
/// (<see cref="ProfileTimelineEntry.IsHighlightRelease"/>), and <see cref="PlatformActivityGroups.Packages"/> brings in
/// every release, routine ones included. That makes the default exactly <see cref="DefaultSections"/>, so the editor
/// can show it as ticked boxes. An empty list is kept as it is: no section is in the highlights, only the items added
/// one by one.
/// </para>
/// <para>
/// On top of the sections, a member can add single items (<see cref="ProfileHighlightChoices.ActivityIds"/>), e.g. one
/// big release that isn't a major version. A hidden item or section stays hidden (<see cref="ProfileDisplay.Apply"/>
/// takes them out before the timeline is built), and an id no longer in the member's activity is ignored. These choices
/// only change the member's own profile timeline.
/// </para>
/// The limits are mirrored client side in <c>profile-display.service.ts</c>.
/// </summary>
public static class ProfileHighlights
{
    /// <summary>The key for a package's first and major releases, without its routine ones.</summary>
    public const string PackageHighlightReleases = "packages-highlights";

    public const int MaxHighlightedItems = 500;

    /// <summary>Every key a member can tick, in the order the editor lists them.</summary>
    public static readonly IReadOnlyList<string> SectionKeys = [.. PlatformActivityGroups.All, PackageHighlightReleases];

    /// <summary>The default highlights as ticked keys: every section except issues, and packages' first and major releases only.</summary>
    public static readonly IReadOnlyList<string> DefaultSections =
    [
        .. PlatformActivityGroups.All.Where(g => g is not PlatformActivityGroups.Issues and not PlatformActivityGroups.Packages),
        PackageHighlightReleases,
    ];

    /// <summary>
    /// True when <paramref name="entry"/> is in the member's highlights: added one by one, or in a ticked section (see the
    /// class summary), or, with no choice stored, not left out by the default rule.
    /// </summary>
    public static bool IsHighlight(ProfileTimelineEntry entry, ProfileHighlightChoices choices)
    {
        if (entry.ActivityId != null && choices.ActivityIds.Contains(entry.ActivityId, StringComparer.Ordinal))
        {
            return true;
        }

        if (choices.Sections is not { } sections)
        {
            return !entry.IsOutsideHighlights;
        }

        if (sections.Contains(entry.Group, StringComparer.Ordinal))
        {
            return true;
        }

        return entry.IsHighlightRelease && sections.Contains(PackageHighlightReleases, StringComparer.Ordinal);
    }

    /// <summary>
    /// The highlight choices stored on a profile row. A section key that no longer exists is left out, so saving the
    /// choices again doesn't fail on it.
    /// </summary>
    public static ProfileHighlightChoices StoredChoices(MemberProfileEntity entity) =>
        new(
            entity.HighlightSections?.Where(s => SectionKeys.Contains(s, StringComparer.Ordinal)).ToList(),
            entity.HighlightedActivityIds);

    /// <summary>
    /// Checks the member's highlight choices and returns them with section keys in their canonical form and order, and
    /// repeated ids removed. A null section list means "the default". Returns false with a message for the member when
    /// anything is out of bounds.
    /// </summary>
    public static bool TryNormalize(
        UpdateProfileHighlightsRequest request,
        [NotNullWhen(true)] out ProfileHighlightChoices? choices,
        [NotNullWhen(false)] out string? error)
    {
        choices = null;

        List<string>? sections = null;
        if (request.Sections != null)
        {
            var requested = new HashSet<string>(StringComparer.Ordinal);
            foreach (var section in request.Sections)
            {
                var key = SectionKeys.FirstOrDefault(k => string.Equals(k, section?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (key == null)
                {
                    error = "That section doesn't exist.";
                    return false;
                }

                requested.Add(key);
            }

            sections = SectionKeys.Where(requested.Contains).ToList();
        }

        var ids = new List<string>();
        foreach (var value in request.ItemIds ?? [])
        {
            if (!ProfileDisplay.TryNormalizeId(value, out var id, out error))
            {
                return false;
            }

            if (!ids.Contains(id, StringComparer.Ordinal))
            {
                ids.Add(id);
            }
        }

        if (ids.Count > MaxHighlightedItems)
        {
            error = $"You can add up to {MaxHighlightedItems} items to your highlights.";
            return false;
        }

        choices = new ProfileHighlightChoices(sections, ids);
        error = null;
        return true;
    }
}

using System.Diagnostics.CodeAnalysis;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// A member's choices of what the activity sections of their profile show: sections switched off, single
/// items hidden, up to <see cref="MaxPinnedItems"/> items pinned to the Featured block with a short note
/// on why, the activity graph switch, and the timeline's preview cards (off for the whole timeline or per item).
/// Validates the choices a member sends and applies the stored ones to a <see cref="CommunityProfile"/>.
/// The limits are mirrored client side in <c>profile-display.service.ts</c>.
/// </summary>
public static class ProfileDisplay
{
    public const int MaxPinnedItems = 3;

    // One or two lines under the pinned item's title.
    public const int MaxPinReasonLength = 200;

    // The same limit as PlatformProfileId.
    public const int MaxActivityIdLength = 100;

    public const int MaxHiddenItems = 500;

    /// <summary>The heading the profile page uses for an activity section.</summary>
    public static string SectionLabel(string group) => group switch
    {
        PlatformActivityGroups.Blog => "Blog posts",
        PlatformActivityGroups.Forum => "Forum highlights",
        PlatformActivityGroups.Packages => "Packages",
        PlatformActivityGroups.Meetups => "Events",
        PlatformActivityGroups.Videos => "Videos",
        PlatformActivityGroups.Social => "Social activity",
        PlatformActivityGroups.PullRequests => "Pull requests",
        PlatformActivityGroups.Issues => "Issues",
        PlatformActivityGroups.Other => "Other activity",
        _ => group,
    };

    /// <summary>
    /// The choices stored on a profile row, with the pins in the member's order. Expects the pins loaded. A switched-off
    /// section that no longer exists is left out, so saving the choices again doesn't fail on it.
    /// </summary>
    public static ProfileDisplayChoices StoredChoices(MemberProfileEntity entity) =>
        new(
            entity.HiddenSections
                .Where(s => PlatformActivityGroups.All.Contains(s, StringComparer.OrdinalIgnoreCase))
                .ToList(),
            entity.HiddenActivityIds,
            entity.PinnedItems
                .OrderBy(p => p.SortOrder)
                .ThenBy(p => p.Id)
                .Select(p => new ProfilePin(p.ActivityId, p.Reason, StoredSnapshot(p)))
                .ToList());

    /// <summary>
    /// Keeps a copy of each pinned item with its pin, so it can still be featured once it is no longer among the
    /// member's latest activity: taken from <paramref name="activity"/> (the owner's activity, choices not applied)
    /// when the item is there, otherwise carried over from the same pin in <paramref name="stored"/>. A pin that is
    /// in neither is rejected, since there is nothing to show for it. Expects choices from <see cref="TryNormalize"/>.
    /// </summary>
    public static bool TryTakeSnapshots(
        ProfileDisplayChoices choices,
        IEnumerable<ProfileFeaturedItem> activity,
        ProfileDisplayChoices stored,
        [NotNullWhen(true)] out ProfileDisplayChoices? withSnapshots,
        [NotNullWhen(false)] out string? error)
    {
        withSnapshots = null;

        var items = activity
            .DistinctBy(i => i.ActivityId, StringComparer.Ordinal)
            .ToDictionary(i => i.ActivityId, StringComparer.Ordinal);
        var storedPins = stored.Pins
            .DistinctBy(p => p.ActivityId, StringComparer.Ordinal)
            .ToDictionary(p => p.ActivityId, StringComparer.Ordinal);

        var pins = new List<ProfilePin>();
        foreach (var pin in choices.Pins)
        {
            if (items.TryGetValue(pin.ActivityId, out var item))
            {
                pins.Add(pin with { Snapshot = Snapshot(item) });
            }
            else if (storedPins.TryGetValue(pin.ActivityId, out var storedPin))
            {
                // Pins saved before the copy was kept have none; they stay as they are.
                pins.Add(pin with { Snapshot = storedPin.Snapshot });
            }
            else
            {
                error = "That item isn't in your activity.";
                return false;
            }
        }

        withSnapshots = choices with { Pins = pins };
        error = null;
        return true;
    }

    /// <summary>
    /// Checks the member's choices and returns them trimmed, with section keys in their canonical form
    /// and repeated hidden ids removed. Returns false with a message for the member when anything is
    /// out of bounds.
    /// </summary>
    public static bool TryNormalize(
        UpdateProfileDisplayRequest request,
        [NotNullWhen(true)] out ProfileDisplayChoices? choices,
        [NotNullWhen(false)] out string? error)
    {
        choices = null;

        var hiddenSections = new List<string>();
        foreach (var section in request.HiddenSections ?? [])
        {
            var group = PlatformActivityGroups.All.FirstOrDefault(g => string.Equals(g, section?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (group == null)
            {
                error = "That section doesn't exist.";
                return false;
            }

            if (!hiddenSections.Contains(group))
            {
                hiddenSections.Add(group);
            }
        }

        var hiddenIds = new List<string>();
        foreach (var value in request.HiddenItemIds ?? [])
        {
            if (!TryNormalizeId(value, out var id, out error))
            {
                return false;
            }

            if (!hiddenIds.Contains(id, StringComparer.Ordinal))
            {
                hiddenIds.Add(id);
            }
        }

        if (hiddenIds.Count > MaxHiddenItems)
        {
            error = $"You can hide up to {MaxHiddenItems} items.";
            return false;
        }

        var requestedPins = request.Pins ?? [];
        if (requestedPins.Count > MaxPinnedItems)
        {
            error = $"You can pin up to {MaxPinnedItems} items.";
            return false;
        }

        var pins = new List<ProfilePin>();
        foreach (var requestedPin in requestedPins)
        {
            if (!TryNormalizeId(requestedPin?.Id, out var id, out error))
            {
                return false;
            }

            if (pins.Any(p => string.Equals(p.ActivityId, id, StringComparison.Ordinal)))
            {
                error = "An item can only be pinned once.";
                return false;
            }

            if (hiddenIds.Contains(id, StringComparer.Ordinal))
            {
                error = "A hidden item can't be pinned.";
                return false;
            }

            var reason = ProfileText.Normalize(requestedPin?.Reason);
            if (reason is { Length: > MaxPinReasonLength })
            {
                error = $"Why you're proud of it must be {MaxPinReasonLength} characters or fewer.";
                return false;
            }

            pins.Add(new ProfilePin(id, reason));
        }

        choices = new ProfileDisplayChoices(hiddenSections, hiddenIds, pins);
        error = null;
        return true;
    }

    /// <summary>
    /// Applies the profile's <see cref="CommunityProfile.DisplayChoices"/>: switched-off sections are emptied,
    /// hidden items removed, and the pinned items in a shown section are set as
    /// <see cref="CommunityProfile.FeaturedItems"/> in the member's order. A pinned item that is no longer among
    /// the loaded activity is shown from the copy kept with its pin, and skipped when there is none. Talks and
    /// badges are not activity sections, so they are left as they are.
    /// </summary>
    public static CommunityProfile Apply(CommunityProfile profile)
    {
        var choices = profile.DisplayChoices;
        if (choices.HiddenSections.Count == 0 && choices.HiddenActivityIds.Count == 0 && choices.Pins.Count == 0)
        {
            return profile;
        }

        var hiddenSections = new HashSet<string>(choices.HiddenSections, StringComparer.OrdinalIgnoreCase);
        var hiddenIds = new HashSet<string>(choices.HiddenActivityIds, StringComparer.Ordinal);

        IReadOnlyList<T> Shown<T>(string group, IReadOnlyList<T> items, Func<T, string?> activityId) =>
            hiddenSections.Contains(group)
                ? []
                : items.Where(item => activityId(item) is not { } id || !hiddenIds.Contains(id)).ToList();

        var shown = profile with
        {
            BlogPosts = Shown(PlatformActivityGroups.Blog, profile.BlogPosts, p => p.ActivityId),
            ForumPosts = Shown(PlatformActivityGroups.Forum, profile.ForumPosts, p => p.ActivityId),
            Packages = Shown(PlatformActivityGroups.Packages, profile.Packages, p => p.ActivityId),
            Meetups = Shown(PlatformActivityGroups.Meetups, profile.Meetups, m => m.ActivityId),
            Videos = Shown(PlatformActivityGroups.Videos, profile.Videos, v => v.ActivityId),
            SocialPosts = Shown(PlatformActivityGroups.Social, profile.SocialPosts, p => p.ActivityId),
            OtherActivities = Shown(PlatformActivityGroups.Other, profile.OtherActivities, a => a.ActivityId),
            PullRequests = Shown(PlatformActivityGroups.PullRequests, profile.PullRequests, p => p.ActivityId),
            Issues = Shown(PlatformActivityGroups.Issues, profile.Issues, i => i.ActivityId),
            // Events attended and talks at Umbraco's events go with the Events section.
            EventsAttended = Shown(PlatformActivityGroups.Meetups, profile.EventsAttended, c => c.ActivityId),
            EventTalks = Shown(PlatformActivityGroups.Meetups, profile.EventTalks, t => t.ActivityId),
            // uProfiles featuring the member are in the Blog posts section.
            UProfiles = Shown(PlatformActivityGroups.Blog, profile.UProfiles, u => u.ActivityId),
            ForumStats = hiddenSections.Contains(PlatformActivityGroups.Forum) ? null : profile.ForumStats,
            ActivityCounts = profile.ActivityCounts?
                .Where(c => !hiddenSections.Contains(ProfileActivityGraph.SectionOf(c.Key)))
                .ToDictionary(c => c.Key, c => c.Value),
        };

        var loadedIds = ActivityItems(profile).Select(i => i.ActivityId).ToHashSet(StringComparer.Ordinal);
        var shownItems = ActivityItems(shown)
            .DistinctBy(i => i.ActivityId, StringComparer.Ordinal)
            .ToDictionary(i => i.ActivityId, StringComparer.Ordinal);

        // The loaded item when it is there, so it is up to date; otherwise the copy kept with the pin. Not for activity
        // added by hand: every shown entry is loaded, so one that isn't was withdrawn or removed by a moderator, and its
        // copy must not keep it featured.
        ProfileFeaturedItem? Featured(ProfilePin pin)
        {
            if (loadedIds.Contains(pin.ActivityId))
            {
                return shownItems.GetValueOrDefault(pin.ActivityId);
            }

            return !ProfileActivityEntry.IsActivityId(pin.ActivityId) && pin.Snapshot is { } snapshot && !hiddenSections.Contains(snapshot.Group) && !hiddenIds.Contains(pin.ActivityId)
                ? snapshot
                : null;
        }

        return shown with
        {
            FeaturedItems = choices.Pins
                .Select(pin => Featured(pin) is { } item ? item with { Reason = pin.Reason } : null)
                .OfType<ProfileFeaturedItem>()
                .ToList(),
        };
    }

    /// <summary>
    /// Every item in the profile's activity sections that has an activity id (and so can be hidden or pinned),
    /// section by section in <see cref="PlatformActivityGroups.All"/> order.
    /// </summary>
    public static IEnumerable<ProfileFeaturedItem> ActivityItems(CommunityProfile profile)
    {
        foreach (var group in PlatformActivityGroups.All)
        {
            IEnumerable<ProfileFeaturedItem> items = group switch
            {
                PlatformActivityGroups.Blog => profile.BlogPosts
                    .Where(p => p.ActivityId != null)
                    .Select(p => new ProfileFeaturedItem(group, p.ActivityId!, p.Title, p.Url, p.Excerpt, p.PublishedAt, p.Source, null))
                    // uProfiles featuring the member are in the Blog posts section too (told apart by their activity id).
                    .Concat(profile.UProfiles
                        .Select(u => new ProfileFeaturedItem(group, u.ActivityId, u.Title, u.Url, null, u.Date, ProfileUProfile.Meta, null))),
                PlatformActivityGroups.Forum => profile.ForumPosts
                    .Where(p => p.ActivityId != null)
                    .Select(p => new ProfileFeaturedItem(group, p.ActivityId!, p.Title, p.Url, null, p.PostedAt, null, null)),
                PlatformActivityGroups.Packages => profile.Packages
                    .Where(p => p.ActivityId != null)
                    .Select(p => new ProfileFeaturedItem(group, p.ActivityId!, p.Name, p.Url, p.Description, p.Date, null, null)),
                // Events attended and talks at Umbraco's events are in the Events section too. They have no page to
                // link to, so a pinned one is a card without a link (the only items in the section that can be: a meet-up
                // needs a page to be pinned).
                PlatformActivityGroups.Meetups => profile.Meetups
                    .Where(m => m.ActivityId != null && m.Url != null)
                    .Select(m => new ProfileFeaturedItem(group, m.ActivityId!, m.EventName, m.Url!, m.Description, m.Date, m.Action, null))
                    .Concat(profile.EventsAttended
                        .Where(c => c.ActivityId != null)
                        .Select(c => new ProfileFeaturedItem(group, c.ActivityId!, c.Title, null, null, c.Date, c.Attendance, null)))
                    .Concat(profile.EventTalks
                        .Where(t => t.ActivityId != null)
                        .Select(t => new ProfileFeaturedItem(group, t.ActivityId!, t.Title, null, null, t.Date, t.SpokeAt, null))),
                PlatformActivityGroups.Videos => profile.Videos
                    .Where(v => v.ActivityId != null)
                    .Select(v => new ProfileFeaturedItem(group, v.ActivityId!, v.Title, v.Url, v.Description, v.PublishedAt, null, null)),
                PlatformActivityGroups.Social => profile.SocialPosts
                    .Where(p => p.ActivityId != null)
                    .Select(p => new ProfileFeaturedItem(group, p.ActivityId!, p.Text, p.Url, null, p.PostedAt, p.Platform, null)),
                PlatformActivityGroups.PullRequests => profile.PullRequests
                    .Where(p => p.ActivityId != null)
                    .Select(p => new ProfileFeaturedItem(group, p.ActivityId!, p.Title, p.Url, null, p.Date, p.Repository, null)),
                PlatformActivityGroups.Issues => profile.Issues
                    .Where(i => i.ActivityId != null)
                    .Select(i => new ProfileFeaturedItem(group, i.ActivityId!, i.Title, i.Url, null, i.Date, i.Repository, null)),
                PlatformActivityGroups.Other => profile.OtherActivities
                    .Where(a => a.ActivityId != null)
                    .Select(a => new ProfileFeaturedItem(group, a.ActivityId!, a.Title, a.Url, a.Description, a.Date, a.Kind, null)),
                _ => [],
            };

            foreach (var item in items)
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// The member's activity <paramref name="items"/> (choices not applied) as the account page lists them: in timeline
    /// order across every section (newest first), each with what the timeline draws for it, taken from its entry in
    /// <paramref name="timeline"/> (<see cref="ProfileTimeline.Entries"/>, cards added by
    /// <see cref="ProfileTimelinePreviewService"/>). An item with no entry of its own (a package without a date, or a
    /// post folded into the same post shared elsewhere) keeps its own details and is placed by its date, undated last.
    /// </summary>
    public static IReadOnlyList<ProfileDisplayItem> DisplayItems(
        IEnumerable<ProfileFeaturedItem> items,
        IReadOnlyList<ProfileTimelineEntry> timeline)
    {
        var entries = new Dictionary<string, (ProfileTimelineEntry Entry, int Index)>(StringComparer.Ordinal);
        for (var index = 0; index < timeline.Count; index++)
        {
            if (timeline[index].ActivityId is { } id)
            {
                entries.TryAdd(id, (timeline[index], index));
            }
        }

        return items
            .DistinctBy(i => i.ActivityId, StringComparer.Ordinal)
            .Select((item, index) =>
            {
                var found = entries.TryGetValue(item.ActivityId, out var e);
                return (Item: item, Index: index, Entry: found ? e.Entry : null, Position: found ? e.Index : int.MaxValue);
            })
            // Entries are newest first with ties in section order, so date then entry position keeps the timeline's order.
            .OrderByDescending(x => x.Item.Date ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.Position)
            .ThenBy(x => x.Index)
            .Select((x, order) =>
            {
                var entry = x.Entry;
                var date = entry?.Date ?? x.Item.Date;
                var month = date?.UtcDateTime;
                return new ProfileDisplayItem(x.Item.ActivityId, x.Item.Title, x.Item.Date)
                {
                    Group = x.Item.Group,
                    IconKey = entry?.IconKey ?? ProfileTimeline.IconKey(x.Item.Group),
                    Url = entry != null ? entry.Url : x.Item.Url,
                    Meta = entry != null ? entry.Meta : x.Item.Source,
                    Description = entry != null ? entry.Description : x.Item.Description,
                    IsRoutineRelease = entry?.IsRoutineRelease ?? false,
                    IsOutsideHighlights = entry?.IsOutsideHighlights ?? false,
                    IsHighlightRelease = entry?.IsHighlightRelease ?? false,
                    Card = entry?.Card,
                    MonthKey = month is { } m ? $"{m.Year:D4}-{m.Month:D2}" : null,
                    MonthLabel = month is { } l ? ProfileTimeline.MonthLabel(l.Year, l.Month) : null,
                    Order = order,
                };
            })
            .ToList();
    }

    internal static bool TryNormalizeId(
        string? value,
        [NotNullWhen(true)] out string? id,
        [NotNullWhen(false)] out string? error)
    {
        id = ProfileText.Normalize(value);
        if (id == null)
        {
            error = "An item id is missing.";
            return false;
        }

        if (id.Length > MaxActivityIdLength)
        {
            id = null;
            error = $"Item ids must be {MaxActivityIdLength} characters or fewer.";
            return false;
        }

        error = null;
        return true;
    }

    private static ProfileFeaturedItem? StoredSnapshot(MemberPinnedItemEntity pin) =>
        pin is { Group: not null, Title: not null }
            ? new ProfileFeaturedItem(
                pin.Group,
                pin.ActivityId,
                pin.Title,
                pin.Url,
                pin.Description,
                pin.DateUtc is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)) : null,
                pin.Source,
                null)
            : null;

    /// <summary>The item cut to fit what a pin stores, or null when its address is too long to keep.</summary>
    private static ProfileFeaturedItem? Snapshot(ProfileFeaturedItem item)
    {
        if (item.Url?.Length > MemberPinnedItemEntity.MaxUrlLength || item.Group.Length > MemberPinnedItemEntity.MaxGroupLength)
        {
            return null;
        }

        return item with
        {
            Title = Shorten(item.Title, MemberPinnedItemEntity.MaxTitleLength)!,
            Description = Shorten(item.Description, MemberPinnedItemEntity.MaxDescriptionLength),
            Source = Shorten(item.Source, MemberPinnedItemEntity.MaxSourceLength),
            Reason = null,
        };
    }

    private static string? Shorten(string? value, int maxLength) =>
        value is { Length: var length } && length > maxLength ? value[..(maxLength - 1)].TrimEnd() + "…" : value;
}

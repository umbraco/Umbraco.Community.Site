using System.Text.Json;
using System.Text.Json.Nodes;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Services;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>What to tell an editor who saved profile links that will show as plain text.</summary>
public sealed record RichTextProfileLinkWarning(string Title, string Detail);

/// <summary>
/// Checks the profile links in a page being saved, so the editor can be warned about ones that will show as plain text
/// (<see cref="RichTextProfileLinkSaveWarningHandler"/>). It only warns: the links are kept, and start working if the
/// profile is shown and listed again.
/// </summary>
public sealed class RichTextProfileLinkCheck(
    RichTextProfilePickerService picker,
    VisibleProfilesService visibleProfilesService,
    IIdKeyMap idKeyMap)
{
    /// <summary>The most link texts one warning names.</summary>
    internal const int MaxNamed = 10;

    /// <summary>A warning when <paramref name="content"/> has profile links that won't be shown on its site, otherwise null.</summary>
    public async Task<RichTextProfileLinkWarning?> CheckAsync(IContent content, CancellationToken cancellationToken = default)
    {
        var values = content.Properties.SelectMany(property => property.Values).Select(value => value.EditedValue).ToList();
        if (FindMarks(values).Count == 0)
        {
            return null;
        }

        // A page that isn't saved yet isn't known to the content tree, so its site is its parent's.
        var pageKey = content.HasIdentity
            ? content.Key
            : idKeyMap.GetKeyForId(content.ParentId, UmbracoObjectTypes.Document) is { Success: true } parent ? parent.Result : (Guid?)null;
        var tenant = pageKey is { } key ? await picker.TenantForAsync(key) : null;

        return await CheckAsync(values, tenant, cancellationToken);
    }

    /// <summary>A warning when <paramref name="values"/> (a page's property values) have profile links that won't be shown on <paramref name="tenant"/>.</summary>
    internal async Task<RichTextProfileLinkWarning?> CheckAsync(IEnumerable<object?> values, ProfileTenant? tenant, CancellationToken cancellationToken = default)
    {
        var marks = FindMarks(values);
        if (marks.Count == 0)
        {
            return null;
        }

        if (tenant is not { ListsProfiles: true })
        {
            return Warning(listsProfiles: false, marks.Select(m => m.Text));
        }

        var keys = marks.Where(m => m.MemberKey.HasValue).Select(m => m.MemberKey!.Value).Distinct().ToList();
        HashSet<Guid> linkable = keys.Count == 0
            ? []
            : (await visibleProfilesService.ListByMemberKeysAsync(tenant, keys, cancellationToken))
                .Where(p => p.IsListedInDirectory)
                .Select(p => p.MemberKey)
                .ToHashSet();

        var unlinkable = marks.Where(m => m.MemberKey is not { } memberKey || !linkable.Contains(memberKey)).Select(m => m.Text);
        return Warning(listsProfiles: true, unlinkable);
    }

    /// <summary>
    /// The profile marks in a page's property values: rich text HTML, or JSON (a rich text value or a block editor's)
    /// holding it, however deeply nested, including JSON stored as a string inside JSON.
    /// </summary>
    internal static IReadOnlyList<RichTextProfileMark> FindMarks(IEnumerable<object?> values)
    {
        var marks = new List<RichTextProfileMark>();
        foreach (var value in values)
        {
            if (value is string text)
            {
                CollectFromString(text, marks, depth: 0);
            }
        }

        return marks;
    }

    /// <summary>The warning for <paramref name="texts"/>, or null when there are none.</summary>
    internal static RichTextProfileLinkWarning? Warning(bool listsProfiles, IEnumerable<string> texts)
    {
        var names = texts.Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0)
        {
            return null;
        }

        var list = NameList(names);
        return listsProfiles
            ? new RichTextProfileLinkWarning(
                "Profile links shown as plain text",
                $"{list} {(names.Count == 1 ? "links to a profile that isn't" : "link to profiles that aren't")} public or listed in the community directory, so {(names.Count == 1 ? "it" : "they")} will show as plain text.")
            : new RichTextProfileLinkWarning(
                "Profile links shown as plain text",
                $"This site doesn't show community profiles, so {list} will show as plain text.");
    }

    private static string NameList(IReadOnlyList<string> names)
    {
        var quoted = names.Take(MaxNamed).Select(n => $"\"{n}\"").ToList();
        if (names.Count > MaxNamed)
        {
            quoted.Add($"{names.Count - MaxNamed} more");
        }

        return quoted.Count == 1 ? quoted[0] : string.Join(", ", quoted[..^1]) + " and " + quoted[^1];
    }

    private static void CollectFromString(string text, List<RichTextProfileMark> marks, int depth)
    {
        if (!text.Contains(RichTextProfileLinks.Attribute, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var trimmed = text.TrimStart();
        if (depth < 8 && (trimmed.StartsWith('{') || trimmed.StartsWith('[')))
        {
            try
            {
                CollectFromJson(JsonNode.Parse(text), marks, depth + 1);
                return;
            }
            catch (JsonException)
            {
                // Not JSON after all: read it as HTML.
            }
        }

        marks.AddRange(RichTextProfileLinks.FindMarks(text));
    }

    private static void CollectFromJson(JsonNode? node, List<RichTextProfileMark> marks, int depth)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (_, child) in obj)
                {
                    CollectFromJson(child, marks, depth);
                }
                break;
            case JsonArray array:
                foreach (var child in array)
                {
                    CollectFromJson(child, marks, depth);
                }
                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                CollectFromString(text, marks, depth);
                break;
        }
    }
}

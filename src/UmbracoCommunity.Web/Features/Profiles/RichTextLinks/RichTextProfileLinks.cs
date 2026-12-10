using System.Text.Encodings.Web;
using HtmlAgilityPack;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>
/// Where a profile link in rich text points: the profile's address on the tenant and its small photo, plus what the
/// hover card shows (<see cref="RichTextProfileCard"/>), when known.
/// </summary>
public sealed record RichTextProfileLinkTarget(string Url, string AvatarUrl, RichTextProfileCard? Card = null);

/// <summary>
/// What a profile link's hover card shows, matching the profile directory's card: photo, name, MVP years (newest
/// first, empty when never an MVP) and headline.
/// </summary>
public sealed record RichTextProfileCard(
    string Name,
    string? Headline,
    string AvatarUrl,
    IReadOnlyList<int> MvpYears,
    bool IsCurrentMvp);

/// <summary>A profile mark in stored rich text: the member it points to (null when the key isn't valid) and its text.</summary>
public sealed record RichTextProfileMark(Guid? MemberKey, string Text);

/// <summary>
/// Turns the profile marks editors add in the rich text editor into links, when the page is rendered.
/// </summary>
/// <remarks>
/// <para>
/// The editor's <em>Link to community profile</em> button stores <c>&lt;span data-community-profile="{member key}"&gt;name&lt;/span&gt;</c>
/// (the <c>communityProfile</c> Tiptap mark in the Extensions client). Nothing else understands that span, so if this
/// step were ever skipped a reader would just see the name. Here each one becomes:
/// </para>
/// <list type="bullet">
/// <item>a link to the profile, with the person's photo in front of the name, when <c>resolve</c> knows the member
/// (a profile that's public and listed in the directory on this tenant); it opens in a new tab. The hover card's
/// details ride along as <c>data-card-*</c> attributes, which <c>dc-profile-link-card</c> in the static assets reads;</item>
/// <item>otherwise just the name as plain text, including when it is already inside a link, as a link in a link isn't
/// valid HTML.</item>
/// </list>
/// <para>Either way the attribute, and so the member key, never reaches the page.</para>
/// <para>
/// In a backoffice block preview (<c>markMissing</c>) a mark that isn't linked stays visible to the editor instead:
/// a <see cref="MissingClass"/> span with a tooltip saying why, styled only by the backoffice preview stylesheet.
/// </para>
/// </remarks>
public static class RichTextProfileLinks
{
    /// <summary>The attribute the Tiptap mark stores the member key in.</summary>
    public const string Attribute = "data-community-profile";

    /// <summary>The size the photo is served at: about twice its size in the text, for sharp screens.</summary>
    public const int AvatarSize = 48;

    /// <summary>The class of a mark that isn't linked, in a backoffice block preview.</summary>
    public const string MissingClass = "dc-profile-link-missing";

    internal const string NotShownTitle =
        "Profile link not shown on the site: the profile isn't public and listed in the community directory, or this site doesn't show profiles.";

    internal const string InsideLinkTitle = "Profile link not shown on the site: it's inside another link.";

    /// <summary>
    /// <paramref name="html"/> with every profile mark replaced. <paramref name="resolve"/> is called at most once, with
    /// the distinct member keys found, and returns the ones that may be linked. With <paramref name="markMissing"/> (a
    /// backoffice block preview), marks that aren't linked are marked for the editor rather than left as plain text.
    /// </summary>
    public static string Render(
        string html,
        Func<IReadOnlyCollection<Guid>, IReadOnlyDictionary<Guid, RichTextProfileLinkTarget>> resolve,
        bool markMissing = false)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains(Attribute, StringComparison.OrdinalIgnoreCase))
        {
            return html;
        }

        var document = new HtmlDocument();
        document.LoadHtml(html);

        var marks = document.DocumentNode.SelectNodes($"//span[@{Attribute}]");
        if (marks is null)
        {
            return html;
        }

        // Decide every mark before changing the document, as unwrapping a mark changes its descendants' ancestors.
        var decisions = marks
            .Select(mark => (Mark: mark, Key: LinkableKey(mark), InsideLink: IsInsideLink(mark)))
            .ToList();

        var keys = decisions.Where(d => d.Key.HasValue).Select(d => d.Key!.Value).Distinct().ToList();
        var targets = keys.Count > 0 ? resolve(keys) : new Dictionary<Guid, RichTextProfileLinkTarget>();

        // Innermost first, so a mark inside another mark is dealt with before its parent moves it.
        for (var i = decisions.Count - 1; i >= 0; i--)
        {
            var (mark, key, insideLink) = decisions[i];
            if (key.HasValue && targets.TryGetValue(key.Value, out var target))
            {
                mark.ParentNode.ReplaceChild(Link(target, mark.InnerHtml), mark);
            }
            else if (markMissing)
            {
                mark.ParentNode.ReplaceChild(Missing(insideLink ? InsideLinkTitle : NotShownTitle, mark.InnerHtml), mark);
            }
            else
            {
                mark.ParentNode.RemoveChild(mark, keepGrandChildren: true);
            }
        }

        return document.DocumentNode.OuterHtml;
    }

    /// <summary>
    /// The profile marks in <paramref name="html"/>, in order: the member key (null when it isn't a valid one) and the
    /// text as the editor wrote it.
    /// </summary>
    public static IReadOnlyList<RichTextProfileMark> FindMarks(string? html)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains(Attribute, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var document = new HtmlDocument();
        document.LoadHtml(html);
        return document.DocumentNode.SelectNodes($"//span[@{Attribute}]") is { } marks
            ? [.. marks.Select(mark => new RichTextProfileMark(
                Guid.TryParse(mark.GetAttributeValue(Attribute, string.Empty), out var key) && key != Guid.Empty ? key : null,
                HtmlEntity.DeEntitize(mark.InnerText).Trim()))]
            : [];
    }

    /// <summary>The member key of a mark that may become a link: a valid key, not inside a link or another mark.</summary>
    private static Guid? LinkableKey(HtmlNode mark)
    {
        if (!Guid.TryParse(mark.GetAttributeValue(Attribute, string.Empty), out var key) || key == Guid.Empty)
        {
            return null;
        }

        return IsInsideLink(mark) ? null : key;
    }

    /// <summary>Whether a mark is inside a link or another mark, where it can't become a link.</summary>
    private static bool IsInsideLink(HtmlNode mark)
    {
        for (var ancestor = mark.ParentNode; ancestor is not null; ancestor = ancestor.ParentNode)
        {
            if (ancestor.Name == "a" || (ancestor.Name == "span" && ancestor.Attributes.Contains(Attribute)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The hover card's details as attributes on the link, or nothing without a card.</summary>
    private static string CardAttributes(RichTextProfileCard? card)
    {
        if (card is null)
        {
            return string.Empty;
        }

        var encoder = HtmlEncoder.Default;
        var attributes = $" data-card-name=\"{encoder.Encode(card.Name)}\" data-card-avatar=\"{encoder.Encode(card.AvatarUrl)}\"";
        if (!string.IsNullOrWhiteSpace(card.Headline))
        {
            attributes += $" data-card-headline=\"{encoder.Encode(card.Headline)}\"";
        }

        if (card.MvpYears.Count > 0)
        {
            attributes += $" data-card-mvp-years=\"{string.Join(",", card.MvpYears)}\"";
            if (card.IsCurrentMvp)
            {
                attributes += " data-card-mvp-current=\"\"";
            }
        }

        return attributes;
    }

    private static HtmlNode Missing(string title, string nameHtml)
    {
        var span = HtmlNode.CreateNode($"<span class=\"{MissingClass}\" title=\"{HtmlEncoder.Default.Encode(title)}\"></span>");
        span.InnerHtml = nameHtml;
        return span;
    }

    private static HtmlNode Link(RichTextProfileLinkTarget target, string nameHtml)
    {
        var encoder = HtmlEncoder.Default;
        var link = HtmlNode.CreateNode(
            $"<a class=\"dc-profile-link\" href=\"{encoder.Encode(target.Url)}\" target=\"_blank\" rel=\"noopener\"{CardAttributes(target.Card)}>" +
            $"<img class=\"dc-profile-link__avatar\" src=\"{encoder.Encode(target.AvatarUrl)}\" alt=\"\" width=\"{AvatarSize}\" height=\"{AvatarSize}\" loading=\"lazy\" decoding=\"async\">" +
            "<span class=\"dc-profile-link__name\"></span>" +
            "<span class=\"sr-only\"> (opens in a new tab)</span>" +
            "</a>");

        link.SelectSingleNode("span[@class='dc-profile-link__name']").InnerHtml = nameHtml;
        return link;
    }
}

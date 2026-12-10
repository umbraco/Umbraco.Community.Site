using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.RichTextLinks;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class RichTextProfileLinksTests
{
    private static readonly Guid Jane = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Hidden = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly RichTextProfileLinkTarget JaneTarget = new("/profiles/jane-doe/", "/media/jane.webp?width=48&height=48");

    private static string Render(string html, Dictionary<Guid, RichTextProfileLinkTarget>? targets = null) =>
        RichTextProfileLinks.Render(html, keys => (targets ?? new()).Where(t => keys.Contains(t.Key)).ToDictionary());

    private static string Mark(Guid key, string name) => $"<span data-community-profile=\"{key}\">{name}</span>";

    [Fact]
    public void Turns_a_linkable_mark_into_a_link_with_the_photo_before_the_name()
    {
        var html = Render($"<p>Thanks to {Mark(Jane, "Jane Doe")}!</p>", new() { [Jane] = JaneTarget });

        Assert.Equal(
            "<p>Thanks to <a class=\"dc-profile-link\" href=\"/profiles/jane-doe/\" target=\"_blank\" rel=\"noopener\">" +
            "<img class=\"dc-profile-link__avatar\" src=\"/media/jane.webp?width=48&amp;height=48\" alt=\"\" width=\"48\" height=\"48\" loading=\"lazy\" decoding=\"async\">" +
            "<span class=\"dc-profile-link__name\">Jane Doe</span>" +
            "<span class=\"sr-only\"> (opens in a new tab)</span></a>!</p>",
            html);
    }

    [Fact]
    public void Keeps_formatting_inside_the_name() =>
        Assert.Contains(
            "<span class=\"dc-profile-link__name\"><strong>Jane</strong> Doe</span>",
            Render($"<p>{Mark(Jane, "<strong>Jane</strong> Doe")}</p>", new() { [Jane] = JaneTarget }));

    [Fact]
    public void Leaves_just_the_name_when_the_profile_may_not_be_linked() =>
        Assert.Equal("<p>Thanks to Jane Doe!</p>", Render($"<p>Thanks to {Mark(Hidden, "Jane Doe")}!</p>", new() { [Jane] = JaneTarget }));

    [Theory]
    [InlineData("not-a-guid")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void Leaves_just_the_name_for_a_missing_or_invalid_key(string key) =>
        Assert.Equal("<p>Jane Doe</p>", Render($"<p><span data-community-profile=\"{key}\">Jane Doe</span></p>", new() { [Jane] = JaneTarget }));

    [Fact]
    public void Marks_a_link_that_wont_show_in_a_block_preview()
    {
        var html = RichTextProfileLinks.Render(
            $"<p>{Mark(Jane, "Jane")} and {Mark(Hidden, "<em>Joe</em>")}</p>",
            _ => new Dictionary<Guid, RichTextProfileLinkTarget> { [Jane] = JaneTarget },
            markMissing: true);

        Assert.Contains("class=\"dc-profile-link\"", html);
        Assert.Contains($"<span class=\"{RichTextProfileLinks.MissingClass}\" title=\"", html);
        Assert.Contains("<em>Joe</em></span></p>", html);
        Assert.DoesNotContain(RichTextProfileLinks.Attribute, html);
    }

    [Fact]
    public void Says_why_in_a_block_preview_when_the_mark_is_inside_a_link()
    {
        var html = RichTextProfileLinks.Render(
            $"<p><a href=\"/elsewhere/\">{Mark(Jane, "Jane")}</a> {Mark(Hidden, "Joe")}</p>",
            _ => new Dictionary<Guid, RichTextProfileLinkTarget> { [Jane] = JaneTarget },
            markMissing: true);

        Assert.Contains("inside another link", html);
        Assert.Contains("isn&#x27;t public and listed", html);
    }

    [Fact]
    public void Never_puts_a_link_inside_a_link()
    {
        var html = Render($"<p><a href=\"/elsewhere/\">{Mark(Jane, "Jane Doe")}</a></p>", new() { [Jane] = JaneTarget });

        Assert.Equal("<p><a href=\"/elsewhere/\">Jane Doe</a></p>", html);
    }

    [Fact]
    public void Links_only_the_outer_of_two_nested_marks()
    {
        var html = Render($"<p>{Mark(Jane, $"Jane {Mark(Jane, "Doe")}")}</p>", new() { [Jane] = JaneTarget });

        Assert.Contains("<span class=\"dc-profile-link__name\">Jane Doe</span>", html);
        Assert.Single(html.Split("<a ").Skip(1));
    }

    [Fact]
    public void Never_leaves_the_member_key_in_the_page()
    {
        var html = Render($"<p>{Mark(Jane, "Jane")} and {Mark(Hidden, "Joe")}</p>", new() { [Jane] = JaneTarget });

        Assert.DoesNotContain("data-community-profile", html);
        Assert.DoesNotContain(Jane.ToString(), html);
        Assert.DoesNotContain(Hidden.ToString(), html);
    }

    [Fact]
    public void Asks_once_with_each_member_only_once()
    {
        var calls = new List<IReadOnlyCollection<Guid>>();
        RichTextProfileLinks.Render(
            $"<p>{Mark(Jane, "Jane")}, {Mark(Hidden, "Joe")} and {Mark(Jane, "Jane again")}</p>",
            keys =>
            {
                calls.Add(keys);
                return new Dictionary<Guid, RichTextProfileLinkTarget>();
            });

        var call = Assert.Single(calls);
        Assert.Equal([Jane, Hidden], call.Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("<p>No marks here, <span class=\"x\">just a span</span>.</p>")]
    public void Leaves_text_without_marks_untouched_and_asks_nothing(string html) =>
        Assert.Equal(html, RichTextProfileLinks.Render(html, _ => throw new InvalidOperationException("Shouldn't ask")));

    [Fact]
    public void Targets_skip_profiles_left_out_of_the_directory()
    {
        var tenant = new ProfileTenant(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);
        var listed = Profile(Jane, "jane-doe", listed: true);
        var unlisted = Profile(Hidden, "joe", listed: false);

        var targets = RichTextProfileLinkResolver.Targets(
            tenant,
            [listed, unlisted],
            (p, size) => $"/avatar/{p.Handle}/{size}",
            _ => ([2026, 2025], true));

        var target = Assert.Single(targets);
        Assert.Equal(Jane, target.Key);
        Assert.Equal("/profiles/jane-doe/", target.Value.Url);
        Assert.Equal("/avatar/jane-doe/48", target.Value.AvatarUrl);

        var card = target.Value.Card;
        Assert.NotNull(card);
        Assert.Equal("jane-doe", card.Name);
        Assert.Equal($"/avatar/jane-doe/{ProfileAvatarUrlResolver.SmallSize}", card.AvatarUrl);
        Assert.Equal([2026, 2025], card.MvpYears);
        Assert.True(card.IsCurrentMvp);
    }

    [Fact]
    public void Puts_the_hover_card_details_on_the_link()
    {
        var target = JaneTarget with
        {
            Card = new RichTextProfileCard("Jane \"JD\" Doe", "Dev & speaker", "/media/jane-card.webp", [2026, 2024], IsCurrentMvp: true),
        };

        var html = Render($"<p>{Mark(Jane, "Jane")}</p>", new() { [Jane] = target });

        Assert.Contains("data-card-name=\"Jane &quot;JD&quot; Doe\"", html);
        Assert.Contains("data-card-avatar=\"/media/jane-card.webp\"", html);
        Assert.Contains("data-card-headline=\"Dev &amp; speaker\"", html);
        Assert.Contains("data-card-mvp-years=\"2026,2024\"", html);
        Assert.Contains("data-card-mvp-current=\"\"", html);
    }

    [Fact]
    public void Leaves_out_the_headline_and_MVP_details_when_there_are_none()
    {
        var target = JaneTarget with { Card = new RichTextProfileCard("Jane", null, "/a.webp", [], IsCurrentMvp: false) };

        var html = Render($"<p>{Mark(Jane, "Jane")}</p>", new() { [Jane] = target });

        Assert.Contains("data-card-name=\"Jane\"", html);
        Assert.DoesNotContain("data-card-headline", html);
        Assert.DoesNotContain("data-card-mvp", html);
    }

    private static VisibleProfile Profile(Guid key, string slug, bool listed) =>
        new(key, slug, slug, slug, Headline: null, AvatarMediaKey: null, DateTime.UtcNow, listed);
}

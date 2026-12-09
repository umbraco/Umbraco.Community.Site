using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Media;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.Navigation;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.RichTextLinks;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>The save warning for profile links that will show as plain text (<see cref="RichTextProfileLinkCheck"/>).</summary>
public class RichTextProfileLinkCheckTests : IDisposable
{
    private static readonly ProfileTenant Community = new(ShowsEnrichedSections: true, ProfilePageUrl: "/profiles/", SignInEnabled: true);
    private static readonly ProfileTenant Codegarden = new(ShowsEnrichedSections: false, ProfilePageUrl: null, SignInEnabled: true);

    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;

    public RichTextProfileLinkCheckTests() => _store = new MemberProfileStore(_database);

    public void Dispose() => _database.Dispose();

    private static string Mark(Guid key, string text) => $"<span data-community-profile=\"{key}\">{text}</span>";

    private static string RichText(string markup) => JsonSerializer.Serialize(new { markup, blocks = new { layout = new { } } });

    [Fact]
    public void Finds_marks_in_rich_text_values_and_in_blocks_however_they_are_stored()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        // A block holding a rich text value as an object, and another holding one serialised as a string.
        var blocks = JsonSerializer.Serialize(new
        {
            contentData = new object[]
            {
                new { values = new object[] { new { alias = "text", value = new { markup = $"<p>{Mark(b, "Bea")}</p>" } } } },
                new { values = new object[] { new { alias = "text", value = RichText($"<p>{Mark(c, "Cy &amp; co")}</p>") } } },
            },
        });

        var marks = RichTextProfileLinkCheck.FindMarks([RichText($"<p>Thanks {Mark(a, "Ann")}</p>"), blocks, "<p>no marks</p>", 42, null]);

        Assert.Equal(
            [new RichTextProfileMark(a, "Ann"), new RichTextProfileMark(b, "Bea"), new RichTextProfileMark(c, "Cy & co")],
            marks);
    }

    [Fact]
    public void Finds_marks_with_invalid_keys_too() =>
        Assert.Equal(
            [new RichTextProfileMark(null, "Ann")],
            RichTextProfileLinkCheck.FindMarks(["<p><span data-community-profile=\"nope\">Ann</span></p>"]));

    [Fact]
    public async Task Says_nothing_when_every_link_will_show()
    {
        var jane = await AddProfileAsync("janedoe", "Jane Doe");

        Assert.Null(await CreateCheck().CheckAsync([RichText(Mark(jane, "Jane"))], Community));
        Assert.Null(await CreateCheck().CheckAsync(["<p>No links</p>"], Community));
    }

    [Fact]
    public async Task Names_the_links_that_will_show_as_plain_text_as_written()
    {
        var jane = await AddProfileAsync("janedoe", "Jane Doe");
        var hidden = await AddProfileAsync("hidden", "Hidden", visible: false);
        var unlisted = await AddProfileAsync("unlisted", "Unlisted", listed: false);

        var warning = await CreateCheck().CheckAsync(
            [RichText($"{Mark(jane, "Jane")} {Mark(hidden, "Hilda")} {Mark(unlisted, "Ulf")} {Mark(Guid.NewGuid(), "Nobody")}")],
            Community);

        Assert.NotNull(warning);
        Assert.Equal(
            "\"Hilda\", \"Ulf\" and \"Nobody\" link to profiles that aren't public or listed in the community directory, so they will show as plain text.",
            warning.Detail);
    }

    [Fact]
    public async Task Names_every_link_on_a_site_without_profiles()
    {
        var jane = await AddProfileAsync("janedoe", "Jane Doe");

        var warning = await CreateCheck().CheckAsync([RichText(Mark(jane, "Jane"))], Codegarden);

        Assert.Equal("This site doesn't show community profiles, so \"Jane\" will show as plain text.", warning?.Detail);
    }

    [Fact]
    public void Names_one_link_in_the_singular() =>
        Assert.Equal(
            "\"Hilda\" links to a profile that isn't public or listed in the community directory, so it will show as plain text.",
            RichTextProfileLinkCheck.Warning(listsProfiles: true, ["Hilda"])?.Detail);

    [Fact]
    public void Names_each_text_once_and_at_most_the_maximum()
    {
        var names = Enumerable.Range(1, RichTextProfileLinkCheck.MaxNamed + 2).Select(i => $"P{i}").Append("P1");

        var detail = RichTextProfileLinkCheck.Warning(listsProfiles: true, names)!.Detail;

        Assert.StartsWith("\"P1\", \"P2\"", detail);
        Assert.Contains($"\"P{RichTextProfileLinkCheck.MaxNamed}\" and 2 more link", detail);
    }

    private RichTextProfileLinkCheck CreateCheck()
    {
        var contentQuery = new Mock<IPublishedContentQuery>();
        contentQuery.Setup(q => q.ContentAtRoot()).Returns([]);
        var visible = new VisibleProfilesService(
            _store,
            new MemberAreaAccess(Mock.Of<IMemberManager>(), contentQuery.Object, NullLogger<MemberAreaAccess>.Instance));
        var picker = new RichTextProfilePickerService(
            visible,
            new ProfileAvatarUrlResolver(Mock.Of<IPublishedContentQuery>(), Mock.Of<IPublishedUrlProvider>(), Mock.Of<IImageUrlGenerator>()),
            Mock.Of<IDocumentNavigationQueryService>(),
            Mock.Of<IPublishedContentCache>(),
            Mock.Of<IPublishedUrlProvider>());

        return new RichTextProfileLinkCheck(picker, visible, Mock.Of<IIdKeyMap>());
    }

    private async Task<Guid> AddProfileAsync(string handle, string name, bool visible = true, bool listed = true)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, handle, name);
        await _store.CompleteOnboardingAsync(memberKey);
        await _store.SetProfileVisibleAsync(memberKey, visible);
        await _store.SetListedInDirectoryAsync(memberKey, listed);
        return memberKey;
    }
}

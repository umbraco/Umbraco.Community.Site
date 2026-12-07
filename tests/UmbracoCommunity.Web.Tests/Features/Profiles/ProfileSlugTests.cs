using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Moq;
using Umbraco.Cms.Core.Security;
using UmbracoCommunity.Web.Features.Profiles.Controllers;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.Profiles.Slugs;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

/// <summary>
/// Members can choose their own profile address. It starts as the GitHub handle, which always redirects to the current
/// address; an address a member leaves is free again; another member's current address or handle can't be taken.
/// </summary>
public class ProfileSlugTests : IDisposable
{
    private readonly MemberProfilesTestDatabase _database = new();
    private readonly MemberProfileStore _store;

    public ProfileSlugTests()
    {
        _store = new MemberProfileStore(_database);
    }

    public void Dispose() => _database.Dispose();

    private async Task<Guid> CreateProfileAsync(string handle, bool visible = true)
    {
        await using (var context = _database.CreateDbContext())
        {
            await context.Database.MigrateAsync();
        }

        var memberKey = Guid.NewGuid();
        await _store.GetOrStartOnboardingAsync(memberKey, handle, handle);
        await _store.CompleteOnboardingAsync(memberKey);
        await _store.SetProfileVisibleAsync(memberKey, visible);
        return memberKey;
    }

    private ProfileApiController CreateController(Guid memberKey, string handle)
    {
        var memberManager = new Mock<IMemberManager>();
        memberManager
            .Setup(m => m.GetCurrentMemberAsync())
            .ReturnsAsync(new MemberIdentityUser { Key = memberKey, UserName = handle });
        return new ProfileApiController(memberManager.Object, _store, null!, null!);
    }

    [Fact]
    public async Task A_new_profile_has_its_GitHub_handle_as_its_address()
    {
        var key = await CreateProfileAsync("Octocat");

        var profile = (await _store.GetByMemberKeyAsync(key))!;
        profile.Slug.Should().Be("Octocat");
        profile.SlugNeedsChoosing.Should().BeFalse();
        (await _store.ResolveSlugAsync("octocat")).Should().Be(new ProfileSlugMatch("Octocat", "Octocat", IsCurrent: true));
    }

    [Fact]
    public async Task A_changed_address_resolves_and_the_handle_redirects_to_it()
    {
        var key = await CreateProfileAsync("octocat");

        (await _store.ChangeSlugAsync(key, "octo")).Result.Should().Be(ProfileSlugChange.Changed);

        (await _store.ResolveSlugAsync("octo")).Should().Be(new ProfileSlugMatch("octocat", "octo", IsCurrent: true));
        (await _store.ResolveSlugAsync("octocat")).Should().Be(new ProfileSlugMatch("octocat", "octo", IsCurrent: false));
    }

    [Fact]
    public async Task After_several_changes_only_the_handle_redirects_and_straight_to_the_current_address()
    {
        var key = await CreateProfileAsync("octocat");
        await _store.ChangeSlugAsync(key, "first");
        await _store.ChangeSlugAsync(key, "second");
        await _store.ChangeSlugAsync(key, "third");

        (await _store.ResolveSlugAsync("octocat")).Should().Be(new ProfileSlugMatch("octocat", "third", IsCurrent: false));
        (await _store.ResolveSlugAsync("first")).Should().BeNull();
        (await _store.ResolveSlugAsync("second")).Should().BeNull();
    }

    [Fact]
    public async Task An_address_a_member_leaves_is_free_for_someone_else()
    {
        var octocat = await CreateProfileAsync("octocat");
        await _store.ChangeSlugAsync(octocat, "seb");
        await _store.ChangeSlugAsync(octocat, "octo");
        var hubot = await CreateProfileAsync("hubot");

        (await _store.ChangeSlugAsync(hubot, "seb")).Result.Should().Be(ProfileSlugChange.Changed);

        (await _store.ResolveSlugAsync("seb")).Should().Be(new ProfileSlugMatch("hubot", "seb", IsCurrent: true));
    }

    [Fact]
    public async Task A_member_can_go_back_to_an_address_they_left()
    {
        var key = await CreateProfileAsync("octocat");
        await _store.ChangeSlugAsync(key, "first");
        await _store.ChangeSlugAsync(key, "second");

        (await _store.ChangeSlugAsync(key, "first")).Result.Should().Be(ProfileSlugChange.Changed);

        (await _store.ResolveSlugAsync("first"))!.IsCurrent.Should().BeTrue();
        (await _store.ResolveSlugAsync("second")).Should().BeNull();
    }

    [Fact]
    public async Task Going_back_to_the_handle_keeps_its_own_case()
    {
        var key = await CreateProfileAsync("OctoCat");
        await _store.ChangeSlugAsync(key, "octo");

        var (result, profile) = await _store.ChangeSlugAsync(key, "octocat");

        result.Should().Be(ProfileSlugChange.Changed);
        profile!.Slug.Should().Be("OctoCat");
        (await _store.ResolveSlugAsync("octocat")).Should().Be(new ProfileSlugMatch("OctoCat", "OctoCat", IsCurrent: true));
    }

    [Theory]
    [InlineData("hubot")] // the other member's handle (and address)
    [InlineData("HUBOT")]
    public async Task Another_members_handle_is_taken(string slug)
    {
        await CreateProfileAsync("hubot");
        var key = await CreateProfileAsync("octocat");

        (await _store.ChangeSlugAsync(key, slug)).Result.Should().Be(ProfileSlugChange.Taken);
    }

    [Fact]
    public async Task Another_members_chosen_address_and_handle_stay_taken_after_they_move_on()
    {
        var hubot = await CreateProfileAsync("hubot");
        await _store.ChangeSlugAsync(hubot, "bot");
        var key = await CreateProfileAsync("octocat");

        (await _store.ChangeSlugAsync(key, "bot")).Result.Should().Be(ProfileSlugChange.Taken);
        (await _store.ChangeSlugAsync(key, "hubot")).Result.Should().Be(ProfileSlugChange.Taken);
    }

    [Fact]
    public async Task A_member_whose_handle_is_already_an_address_gets_a_stand_in_and_is_asked_to_choose()
    {
        var first = await CreateProfileAsync("someone");
        await _store.ChangeSlugAsync(first, "seb");

        var key = await CreateProfileAsync("seb");

        var profile = (await _store.GetByMemberKeyAsync(key))!;
        profile.Slug.Should().Be("seb-2");
        profile.SlugNeedsChoosing.Should().BeTrue();

        // The address stays with the member who chose it; the newcomer's handle doesn't take it over.
        (await _store.ResolveSlugAsync("seb"))!.Handle.Should().Be("someone");
        (await _store.ResolveSlugAsync("seb-2"))!.Handle.Should().Be("seb");
    }

    [Fact]
    public async Task Keeping_the_stand_in_address_counts_as_choosing_it()
    {
        var first = await CreateProfileAsync("someone");
        await _store.ChangeSlugAsync(first, "seb");
        var key = await CreateProfileAsync("seb");

        var (result, profile) = await _store.ChangeSlugAsync(key, "seb-2");

        result.Should().Be(ProfileSlugChange.Unchanged);
        profile!.SlugNeedsChoosing.Should().BeFalse();
    }

    [Fact]
    public async Task A_hidden_profile_is_resolved_but_marked_not_visible()
    {
        var key = await CreateProfileAsync("octocat", visible: false);
        await _store.ChangeSlugAsync(key, "octo");

        (await _store.ResolveSlugAsync("octocat"))!.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task An_unknown_address_resolves_to_nothing()
    {
        await CreateProfileAsync("octocat");

        (await _store.ResolveSlugAsync("nobody")).Should().BeNull();
    }

    [Fact]
    public async Task Visible_profiles_are_listed_by_their_address()
    {
        var key = await CreateProfileAsync("octocat");
        await _store.ChangeSlugAsync(key, "octo");

        (await _store.ListVisibleAsync()).Select(p => p.Slug).Should().Equal("octo");
    }

    [Theory]
    [InlineData("Seb", "seb")]
    [InlineData("  sebastiaan-j  ", "sebastiaan-j")]
    [InlineData("a", "a")]
    public void Valid_addresses_are_trimmed_and_lower_cased(string input, string expected) =>
        ProfileSlug.Normalize(input).Should().Be(expected);

    [Theory]
    [InlineData("")]
    [InlineData("-seb")]
    [InlineData("seb-")]
    [InlineData("se--b")]
    [InlineData("se b")]
    [InlineData("seb/other")]
    [InlineData("séb")]
    [InlineData("a234567890123456789012345678901234567890")] // 40 characters
    public void Invalid_addresses_are_refused(string input) => ProfileSlug.Normalize(input).Should().BeNull();

    [Fact]
    public void Stand_in_addresses_stay_within_the_length_limit()
    {
        var handle = new string('a', ProfileSlug.MaxLength);

        ProfileSlug.Alternatives(handle).Take(20).Should().OnlyContain(s => s.Length <= ProfileSlug.MaxLength && ProfileSlug.IsValid(s));
    }

    [Fact]
    public async Task The_api_saves_a_new_address_lower_cased()
    {
        var key = await CreateProfileAsync("octocat");

        var result = await CreateController(key, "octocat").UpdateSlug(new UpdateProfileSlugRequest("Octo"), default);

        result.Should().BeOfType<OkObjectResult>().Which.Value.Should().Be(new ProfileSlugResponse("octo"));
    }

    [Fact]
    public async Task The_api_refuses_an_invalid_address()
    {
        var key = await CreateProfileAsync("octocat");

        var result = await CreateController(key, "octocat").UpdateSlug(new UpdateProfileSlugRequest("no spaces"), default);

        result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task The_api_answers_409_for_an_address_in_use()
    {
        await CreateProfileAsync("hubot");
        var key = await CreateProfileAsync("octocat");

        var result = await CreateController(key, "octocat").UpdateSlug(new UpdateProfileSlugRequest("hubot"), default);

        result.Should().BeOfType<ConflictObjectResult>();
    }
}

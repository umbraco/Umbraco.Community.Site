using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Models;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Profiles;

public class ProfileMvpTests
{
    private const string Handle = "octocat";

    private static readonly ProfileIdentity Identity =
        new("The Octocat", null, null, null, null, null, false, [], Handle, null, [], false);

    private static MvpYear Year(int year, params string[] handles) =>
        new(year, handles.Select(h => new MvpMember(h, false, "https://example.dev/a.png", null, h)).ToList());

    [Fact]
    public void A_member_in_the_newest_year_is_a_current_mvp()
    {
        var result = ProfileMvp.Apply(Identity, null, [Year(2025, Handle), Year(2026, Handle, "someone")]);

        Assert.True(result.IsMvp);
        Assert.True(result.IsCurrentMvp);
        Assert.Equal(new[] { 2026, 2025 }, result.MvpYears);
    }

    [Fact]
    public void A_member_missing_from_the_newest_year_is_a_past_mvp()
    {
        var result = ProfileMvp.Apply(Identity, null, [Year(2024, Handle), Year(2026, "someone")]);

        Assert.True(result.IsMvp);
        Assert.False(result.IsCurrentMvp);
        Assert.Equal(new[] { 2024 }, result.MvpYears);
    }

    [Fact]
    public void A_member_who_was_never_an_mvp_is_left_alone()
    {
        var result = ProfileMvp.Apply(Identity, [], [Year(2026, "someone")]);

        Assert.Same(Identity, result);
    }

    [Fact]
    public void Platform_years_win_over_the_list_and_can_be_newer_than_it()
    {
        var result = ProfileMvp.Apply(Identity, [2027, 2026, 2026], [Year(2026, Handle)]);

        Assert.Equal(new[] { 2027, 2026 }, result.MvpYears);
        Assert.True(result.IsCurrentMvp);
    }

    [Fact]
    public void The_handle_is_matched_without_regard_to_case()
    {
        var result = ProfileMvp.Apply(Identity with { GitHubHandle = "OctoCat" }, null, [Year(2026, Handle)]);

        Assert.True(result.IsCurrentMvp);
    }

    [Fact]
    public void Resolve_gives_the_same_answer_without_a_profile()
    {
        var (years, isCurrent) = ProfileMvp.Resolve(Handle, null, [Year(2024, Handle), Year(2026, "someone")]);

        Assert.Equal(new[] { 2024 }, years);
        Assert.False(isCurrent);
        Assert.Empty(ProfileMvp.Resolve(null, null, [Year(2026, Handle)]).Years);
    }
}

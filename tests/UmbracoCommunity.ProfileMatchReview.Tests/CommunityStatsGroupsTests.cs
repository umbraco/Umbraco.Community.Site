using UmbracoCommunity.ProfileMatchReview.CommunityStats;
using UmbracoCommunity.Web.Features.Mvp.Models;
using Xunit;

namespace UmbracoCommunity.ProfileMatchReview.Tests;

public class CommunityStatsGroupsTests
{
    private static MvpMember Mvp(string? handle) => new("Someone", false, "", null, handle);

    private static readonly IReadOnlyList<MvpYear> Years =
    [
        new(2025, [Mvp("past-mvp"), Mvp("Both-Years")]),
        new(2026, [Mvp("current-mvp"), Mvp("both-years"), Mvp(null)]),
    ];

    [Theory]
    [InlineData("current-mvp", MvpStatus.Current)]
    [InlineData("CURRENT-MVP", MvpStatus.Current)]
    [InlineData("both-years", MvpStatus.Current)]
    [InlineData("past-mvp", MvpStatus.Past)]
    [InlineData("someone-else", MvpStatus.No)]
    [InlineData("", MvpStatus.No)]
    public void MvpStatusOf_comes_from_the_mvp_list(string handle, MvpStatus expected)
    {
        Assert.Equal(expected, CommunityStatsGroups.MvpStatusOf(handle, Years));
    }

    [Fact]
    public void MvpStatusOf_is_no_with_an_empty_list()
    {
        Assert.Equal(MvpStatus.No, CommunityStatsGroups.MvpStatusOf("current-mvp", []));
    }

    [Theory]
    [InlineData(TeammateCheck.Teammate, false, HqStatus.Yes)]
    [InlineData(TeammateCheck.NotTeammate, true, HqStatus.Yes)]
    [InlineData(TeammateCheck.Pending, true, HqStatus.Yes)]
    [InlineData(TeammateCheck.Failed, true, HqStatus.Yes)]
    [InlineData(TeammateCheck.NotTeammate, false, HqStatus.No)]
    [InlineData(TeammateCheck.Pending, false, HqStatus.Unknown)]
    [InlineData(TeammateCheck.Failed, false, HqStatus.Unknown)]
    public void HqStatusOf_is_the_platform_or_the_member_group(TeammateCheck teammate, bool inGroup, HqStatus expected)
    {
        Assert.Equal(expected, CommunityStatsGroups.HqStatusOf(teammate, inGroup));
    }
}

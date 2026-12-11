using UmbracoCommunity.Web.Features.Mvp.Models;
using UmbracoCommunity.Web.Features.Profiles;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// The groups the Community stats dashboard counts members in. Pure, so it can be tested without a database or platform.
/// </summary>
public static class CommunityStatsGroups
{
    /// <summary>
    /// The member group editors tick on a member's Groups tab to count them as HQ when the content platform doesn't know
    /// them as a teammate. Created by Umbraco Deploy from
    /// <c>umbraco/Deploy/Revision/member-group__91af427ed5cc47c8a47c965d752e33d6.uda</c>, like Early access.
    /// </summary>
    public const string HqMemberGroupName = "Umbraco HQ";

    /// <summary>
    /// The member's place on the MVP list in the site, matched on GitHub handle (case-insensitive) by the same rule as the
    /// profile's MVP pill (<see cref="ProfileMvp.Resolve"/>), without asking the platform for MVP years.
    /// </summary>
    public static MvpStatus MvpStatusOf(string? handle, IReadOnlyList<MvpYear> listedYears)
    {
        var (years, isCurrent) = ProfileMvp.Resolve(handle, platformYears: null, listedYears);
        return years.Count == 0 ? MvpStatus.No
            : isCurrent ? MvpStatus.Current
            : MvpStatus.Past;
    }

    /// <summary>
    /// HQ when the member is in the <see cref="HqMemberGroupName"/> group or the platform marks them as a teammate; not
    /// HQ only when the platform has answered that they aren't; otherwise unknown.
    /// </summary>
    public static HqStatus HqStatusOf(TeammateCheck teammate, bool isInHqGroup) =>
        isInHqGroup || teammate == TeammateCheck.Teammate ? HqStatus.Yes
            : teammate == TeammateCheck.NotTeammate ? HqStatus.No
            : HqStatus.Unknown;
}

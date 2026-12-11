namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>Which members are in the <see cref="CommunityStatsGroups.HqMemberGroupName"/> member group.</summary>
public interface IHqMemberGroupReader
{
    /// <summary>The keys among <paramref name="memberKeys"/> of members in the group.</summary>
    Task<IReadOnlySet<Guid>> GetMembersInGroupAsync(IReadOnlyCollection<Guid> memberKeys, CancellationToken ct = default);
}

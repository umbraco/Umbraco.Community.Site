using Umbraco.Cms.Core.Services;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// <see cref="IHqMemberGroupReader"/> for external members (every community member, once migrated). Umbraco has no way to
/// list the members of a group for external members, so each member's groups are read in turn; when the group doesn't
/// exist nothing is read at all. A member not yet migrated to an external member has no groups here.
/// </summary>
public sealed class ExternalMemberHqGroupReader : IHqMemberGroupReader
{
    private readonly IExternalMemberService _externalMemberService;
    private readonly IMemberGroupService _memberGroupService;

    public ExternalMemberHqGroupReader(IExternalMemberService externalMemberService, IMemberGroupService memberGroupService)
    {
        _externalMemberService = externalMemberService;
        _memberGroupService = memberGroupService;
    }

    public async Task<IReadOnlySet<Guid>> GetMembersInGroupAsync(IReadOnlyCollection<Guid> memberKeys, CancellationToken ct = default)
    {
        if (memberKeys.Count == 0 || await _memberGroupService.GetByNameAsync(CommunityStatsGroups.HqMemberGroupName) == null)
        {
            return new HashSet<Guid>();
        }

        var inGroup = new HashSet<Guid>();
        foreach (var key in memberKeys)
        {
            ct.ThrowIfCancellationRequested();
            var roles = await _externalMemberService.GetRolesAsync(key);
            if (roles.Contains(CommunityStatsGroups.HqMemberGroupName, StringComparer.OrdinalIgnoreCase))
            {
                inGroup.Add(key);
            }
        }

        return inGroup;
    }
}

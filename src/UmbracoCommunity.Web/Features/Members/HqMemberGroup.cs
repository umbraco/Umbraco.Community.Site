using Umbraco.Cms.Core.Services;

namespace UmbracoCommunity.Web.Features.Members;

/// <summary>
/// The <c>Umbraco HQ</c> member group: editors tick it on a member's Groups tab for people who work at Umbraco HQ but
/// whom the content platform doesn't know as a teammate. Created by Umbraco Deploy from
/// <c>umbraco/Deploy/Revision/member-group__91af427ed5cc47c8a47c965d752e33d6.uda</c>, like Early access. The Community
/// activity block and the Community stats dashboard both count its members as HQ.
/// </summary>
public static class HqMemberGroup
{
    public const string Name = "Umbraco HQ";

    /// <summary>
    /// Whether the group exists, so callers can skip reading every member's groups when it doesn't.
    /// </summary>
    public static async Task<bool> ExistsAsync(IMemberGroupService memberGroupService) =>
        await memberGroupService.GetByNameAsync(Name) != null;

    /// <summary>
    /// Whether the (external) member is in the group. Umbraco can't list a group's external members, so it's read per
    /// member. A member not yet migrated to an external member has no groups here.
    /// </summary>
    public static async Task<bool> IsMemberAsync(IExternalMemberService externalMemberService, Guid memberKey) =>
        (await externalMemberService.GetRolesAsync(memberKey)).Contains(Name, StringComparer.OrdinalIgnoreCase);
}

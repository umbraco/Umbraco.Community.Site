namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// A profile an anonymous visitor can see on a tenant (see <see cref="VisibleProfilesService"/>): what a list of
/// profiles needs to show and link to it. <see cref="Handle"/> is the internal key (MVP years, activity); the public
/// address is <see cref="Slug"/>.
/// </summary>
/// <param name="Name">The name the profile shows (<c>MemberProfileEntity.EffectiveDisplayName</c>).</param>
/// <param name="Headline">The member's own headline, null when they have none.</param>
/// <param name="AvatarMediaKey">An uploaded photo, null for the GitHub one; turn it into a URL with <see cref="ProfileAvatarUrlResolver"/>.</param>
/// <param name="IsListedInDirectory">
/// The member's choice to appear in the profile directory (<c>MemberProfileEntity.IsListedInDirectory</c>). The
/// directory, the site search and the community activity feed leave out members who switched it off; the profile is public either way.
/// </param>
/// <param name="IsTeammate">
/// True when the content platform marks the member as working at Umbraco HQ (<c>MemberProfileEntity.IsTeammate</c>);
/// the community activity feed leaves them out.
/// </param>
public sealed record VisibleProfile(
    Guid MemberKey,
    string Handle,
    string Slug,
    string Name,
    string? Headline,
    Guid? AvatarMediaKey,
    DateTime UpdatedUtc,
    bool IsListedInDirectory = true,
    bool IsTeammate = false);

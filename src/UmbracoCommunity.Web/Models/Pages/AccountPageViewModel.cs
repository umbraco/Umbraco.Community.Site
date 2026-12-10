using Umbraco.Cms.Core.Models.PublishedContent;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Models.ViewModels.Components;

namespace UmbracoCommunity.Web.Models.Pages;

public class AccountPageViewModel(IPublishedContent currentPage) : PageViewModelBase(currentPage)
{
    /// <summary>
    /// False when the member signed up but the member area isn't open to them yet (sign-in switched off on this site and
    /// not in Early access, see <c>MemberAreaAccess</c>): the page then only says so and offers sign-out and deletion.
    /// </summary>
    public bool IsMemberAreaOpen { get; set; } = true;

    public string? DisplayName { get; set; }
    public string? GitHubHandle { get; set; }
    public string? Email { get; set; }

    /// <summary>The home page of the tenant this account page belongs to: where a member lands after deleting their account.</summary>
    public string HomeUrl { get; set; } = "/";
    public string? AvatarUrl { get; set; }

    /// <summary>True when the member has uploaded their own photo instead of using their GitHub avatar.</summary>
    public bool HasCustomAvatar { get; set; }

    /// <summary>The member's own headline. Null = no headline is shown (there is no GitHub fallback).</summary>
    public string? Headline { get; set; }

    /// <summary>The member's own bio. Null = no bio is shown (there is no GitHub fallback).</summary>
    public string? Bio { get; set; }

    /// <summary>
    /// True once the member's profile has been set up (automatically, on sign-in) — gates the profile editors and the
    /// public profile link. False only when that setup failed; it is retried on the next page load.
    /// </summary>
    public bool OnboardingCompleted { get; set; }

    /// <summary>True when the member has chosen to show their profile to everyone. New profiles start hidden.</summary>
    public bool IsProfileVisible { get; set; }

    /// <summary>True when the member wants their profile listed in the profile directory (on by default).</summary>
    public bool IsListedInDirectory { get; set; } = true;

    /// <summary>The tenant's profile directory page, or null when it has none (then there is no listing choice to make).</summary>
    public string? DirectoryUrl { get; set; }

    /// <summary>When the member last agreed to the privacy policy (UTC), or null when they signed up before it was asked.</summary>
    public DateTime? PrivacyPolicyAcceptedUtc { get; set; }

    /// <summary>
    /// True when the member may choose what the activity sections of their profile show (see
    /// <c>ProfileAccessService.CanChooseProfileDisplayAsync</c>).
    /// </summary>
    public bool CanChooseProfileDisplay { get; set; }

    /// <summary>True when the member may add activity to their profile by hand (see <c>ProfileAccessService.CanAddActivityAsync</c>).</summary>
    public bool CanAddActivity { get; set; }

    /// <summary>
    /// True when the member is offered links found for them and can say a source is not theirs (see
    /// <c>ProfileAccessService.CanMatchLinksAsync</c>).
    /// </summary>
    public bool CanMatchLinks { get; set; }

    /// <summary>The member's public profile URL, once claimed.</summary>
    public string? ProfileUrl { get; set; }

    /// <summary>The public profile URL without the member's address, ending in a slash, once onboarding is done.</summary>
    public string? ProfileBaseUrl { get; set; }

    /// <summary>The last part of <see cref="ProfileUrl"/>, which the member can change.</summary>
    public string? ProfileSlug { get; set; }

    /// <summary>
    /// True when the member's GitHub handle was already another member's profile address when they joined, so they
    /// have a stand-in address and are asked to choose their own.
    /// </summary>
    public bool ProfileSlugNeedsChoosing { get; set; }

    /// <summary>
    /// The Umbraco MVP badges the member can download, newest first: one per MVP year that can be issued. Empty hides
    /// the badge section.
    /// </summary>
    public IReadOnlyList<MvpBadgeDownload> MvpBadges { get; set; } = [];

    /// <summary>
    /// What the member's public profile shows in its header (name, headline, bio, photo, links, MVP), for the account
    /// page's preview of it. Set for every signed-in member; before onboarding only the name and photo are known.
    /// </summary>
    public ProfileIdentity ProfileIdentity { get; set; } = null!;

    /// <summary>The forum badges the member chose to show, as the header's badge row shows them. Empty for none.</summary>
    public IReadOnlyList<ProfileBadge> ProfileBadges { get; set; } = [];

    /// <summary>The season card section, or null when the member isn't offered a season card now.</summary>
    public SeasonCardPanelViewModel? SeasonCardPanel { get; set; }

    /// <summary>When the external platform last synced this member's profile data, if known.</summary>
    public DateTimeOffset? LastSyncedAt { get; set; }
}

/// <param name="Year">The MVP year of the badge.</param>
/// <param name="DownloadUrl">Where the member downloads it with the Open Badges data baked in.</param>
/// <param name="ImageUrl">The plain badge image, shown as a preview next to the download link.</param>
/// <param name="IsCurrent">Whether it is the badge of the current MVP year (the others are past years).</param>
public sealed record MvpBadgeDownload(int Year, string DownloadUrl, string ImageUrl, bool IsCurrent);

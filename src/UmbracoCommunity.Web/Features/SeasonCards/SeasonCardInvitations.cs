using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.Members.SignUp;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// The share page's "What community animal are you?" invitation. For a signed-in member <see cref="PrimaryUrl"/> is
/// their account page's Umbraco Wrapped panel; for a visitor it is the onboarding page's sign-up section and
/// <see cref="SecondaryUrl"/> the onboarding page itself ("I already have a profile"), both bringing them back to that
/// panel after signing in.
/// </summary>
public sealed record SeasonCardCallToAction(bool IsSignedIn, string PrimaryUrl, string? SecondaryUrl = null);

/// <summary>The header's "Your Umbraco Wrapped" link, and whether it is marked new (no card made this season yet).</summary>
public sealed record SeasonCardMenuLink(string Url, bool IsNew);

/// <summary>
/// Invites people to make their own Umbraco Wrapped card: the share page's call to action and the header's link. Both
/// only while a season is open to the person, as the account page's panel (<see cref="SeasonCardPanelService"/>) is.
/// All URLs are the current request's tenant's.
/// </summary>
public sealed class SeasonCardInvitations
{
    /// <summary>The id of the account page's Umbraco Wrapped panel.</summary>
    public const string PanelAnchor = "season-card";

    private readonly IMemberManager _memberManager;
    private readonly MemberAreaAccess _memberArea;
    private readonly SeasonCardAccessService _access;
    private readonly SeasonCardService _seasonCards;
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly ILogger<SeasonCardInvitations> _logger;

    public SeasonCardInvitations(
        IMemberManager memberManager,
        MemberAreaAccess memberArea,
        SeasonCardAccessService access,
        SeasonCardService seasonCards,
        IPublishedUrlProvider publishedUrlProvider,
        ILogger<SeasonCardInvitations> logger)
    {
        _memberManager = memberManager;
        _memberArea = memberArea;
        _access = access;
        _seasonCards = seasonCards;
        _publishedUrlProvider = publishedUrlProvider;
        _logger = logger;
    }

    /// <summary>The account page's Umbraco Wrapped panel: <paramref name="accountPageUrl"/> with <see cref="PanelAnchor"/>.</summary>
    public static string WrappedUrl(string accountPageUrl)
    {
        var end = accountPageUrl.IndexOf('#');
        return (end < 0 ? accountPageUrl : accountPageUrl[..end]) + "#" + PanelAnchor;
    }

    /// <summary>The share page's call to action for whoever is viewing <paramref name="page"/>, or null when there is none.</summary>
    public async Task<SeasonCardCallToAction?> ForSharePageAsync(IPublishedContent page)
    {
        if (!_access.IsEnabled)
        {
            return null;
        }

        var accountPageUrl = UrlOf(page.GetSingletonPage<AccountPage>());
        if (_memberManager.IsLoggedIn())
        {
            var member = await _memberManager.GetCurrentMemberAsync();
            var seasonYear = member == null ? null : await _access.GetAvailableSeasonYearAsync(member);
            if (member == null || seasonYear == null || !await _memberArea.IsOpenAsync(page))
            {
                return null;
            }

            // The same cached check as the header's "new" marker; a member who has made a card needs no invitation.
            var link = await MenuLinkAsync(member.Key, seasonYear.Value, accountPageUrl ?? string.Empty);
            return ForMember(seasonOpen: true, memberAreaOpen: true, hasCard: !link.IsNew, accountPageUrl);
        }

        return ForVisitor(
            _access.CurrentSeasonYear() != null,
            page.GetSiteSettings()?.EnableMemberSignIn ?? false,
            UrlOf(page.GetSingletonPage<OnboardingPage>()),
            accountPageUrl);
    }

    /// <summary>
    /// For a signed-in member: "Make my card", to their account page's panel, while a season is open to them, the
    /// member area is open for them on this tenant and they haven't made a card this season yet.
    /// </summary>
    internal static SeasonCardCallToAction? ForMember(bool seasonOpen, bool memberAreaOpen, bool hasCard, string? accountPageUrl) =>
        seasonOpen && memberAreaOpen && !hasCard && !string.IsNullOrEmpty(accountPageUrl)
            ? new SeasonCardCallToAction(IsSignedIn: true, WrappedUrl(accountPageUrl))
            : null;

    /// <summary>
    /// For a visitor who isn't signed in: sign up (the onboarding page's create-profile section) or sign in (the
    /// onboarding page), coming back to the account page's panel. Only while the season is open, member sign-in is on
    /// for the tenant (otherwise a new member would only be told profiles aren't open yet) and the tenant has both pages.
    /// </summary>
    internal static SeasonCardCallToAction? ForVisitor(bool seasonOpen, bool signInEnabled, string? onboardingPageUrl, string? accountPageUrl)
    {
        if (!seasonOpen || !signInEnabled || string.IsNullOrEmpty(onboardingPageUrl) || string.IsNullOrEmpty(accountPageUrl))
        {
            return null;
        }

        // The return URL must be a local path: the account page's path (its URL is absolute on a tenant with a domain).
        var returnUrl = WrappedUrl(SignInLinks.PathOf(accountPageUrl));
        var signIn = SignInLinks.ToOnboarding(onboardingPageUrl, returnUrl);
        return new SeasonCardCallToAction(IsSignedIn: false, signIn + "#" + SignInLinks.CreateProfileAnchor, signIn);
    }

    /// <summary>
    /// The header's link for the signed-in member, or null when there is none (no account page, no season open to them,
    /// the member area closed for them). Marked new while they have made no card this season; if that can't be read, it
    /// isn't marked.
    /// </summary>
    public async Task<SeasonCardMenuLink?> ForMenuAsync(IPublishedContent page, string? accountPageUrl, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(accountPageUrl) || !_access.IsEnabled)
        {
            return null;
        }

        var member = await _memberManager.GetCurrentMemberAsync();
        if (member == null
            || await _access.GetAvailableSeasonYearAsync(member) is not { } seasonYear
            || !await _memberArea.IsOpenAsync(page))
        {
            return null;
        }

        return await MenuLinkAsync(member.Key, seasonYear, accountPageUrl, cancellationToken);
    }

    /// <summary>The header's link for a member a season is open to; not marked new when their cards can't be read.</summary>
    internal async Task<SeasonCardMenuLink> MenuLinkAsync(Guid memberKey, int seasonYear, string accountPageUrl, CancellationToken cancellationToken = default)
    {
        bool hasCard;
        try
        {
            hasCard = await _seasonCards.HasCardAsync(memberKey, seasonYear, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Could not read whether member {MemberKey} has made an Umbraco Wrapped card; not marking it new", memberKey);
            hasCard = true;
        }

        return new SeasonCardMenuLink(WrappedUrl(accountPageUrl), IsNew: !hasCard);
    }

    private string? UrlOf(IPublishedContent? content)
    {
        var url = content?.Url(_publishedUrlProvider);
        return string.IsNullOrEmpty(url) || url == "#" ? null : url;
    }
}

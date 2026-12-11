using Umbraco.Cms.Core.Models;
using UmbracoCommunity.Web.Models.ViewModels.Components.Navigation;

namespace UmbracoCommunity.Web.Models.ViewModels.Components;

public class MenuViewModel
{
    private readonly List<INavigationElement> _topLevelNavigationItems = [];

    public MenuViewModel() { }

    public string? SiteName { get; set; }

    public bool HasSearchPage => !string.IsNullOrEmpty(SearchPageUrl);

    public bool HasHeroLayout => !string.IsNullOrEmpty(HeroLayout);

    public string? SearchPageUrl { get; set; }

    public string? AccountPageUrl { get; set; }

    /// <summary>
    /// The tenant's onboarding page, where the header's "Sign in" goes (every GitHub sign-in starts there). Null when
    /// the tenant has none: then there is no sign-in button.
    /// </summary>
    public string? OnboardingPageUrl { get; set; }

    public string? HeroLayout { get; set; }

    public MediaWithCrops? Logo { get; set; }

    public NavigationLink? CallToActionButton { get; set; }

    public bool IsSignInEnabled { get; set; }
    public bool IsSignedIn { get; set; }
    public string? MemberDisplayName { get; set; }
    public string? MemberAvatarUrl { get; set; }

    /// <summary>
    /// The signed-in member's Umbraco Wrapped panel on their account page, or null while no season is open to them (or
    /// the member area is closed for them). Shown in the avatar menu and the mobile menu's account section.
    /// </summary>
    public string? WrappedUrl { get; set; }

    /// <summary>True while a season is open to the member and they haven't made a card yet: the dot and the "New" pill.</summary>
    public bool HasNewWrapped { get; set; }

    /// <summary>The avatar link's accessible name, which also carries what the dot means.</summary>
    public string MemberAccountLabel =>
        $"{MemberDisplayName} — account{(HasNewWrapped && WrappedUrl != null ? ", new: Umbraco Wrapped" : string.Empty)}";

    public IReadOnlyList<INavigationElement> TopLevelNavigationItems => _topLevelNavigationItems.AsReadOnly();

    public void AddTopLevelNavigationItem(INavigationElement navigationElement) => _topLevelNavigationItems.Add(navigationElement);
}

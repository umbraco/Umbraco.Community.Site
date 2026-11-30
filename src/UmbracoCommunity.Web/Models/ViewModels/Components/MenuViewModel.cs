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

    public IReadOnlyList<INavigationElement> TopLevelNavigationItems => _topLevelNavigationItems.AsReadOnly();

    public void AddTopLevelNavigationItem(INavigationElement navigationElement) => _topLevelNavigationItems.Add(navigationElement);
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Security;
using Umbraco.Cms.Core.Web;
using Umbraco.Cms.Web.Common.Controllers;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Extensions;
using UmbracoCommunity.Web.Features.Members;
using UmbracoCommunity.Web.Features.OpenBadges;
using UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.Data.Entities;
using UmbracoCommunity.Web.Features.Profiles.Models;
using UmbracoCommunity.Web.Features.SeasonCards;
using UmbracoCommunity.Web.Models.Pages;
using UmbracoCommunity.Web.Models.PublishedModels;

namespace UmbracoCommunity.Web.Controllers.Render;

public class AccountPageController : RenderController
{
    private readonly IMemberManager _memberManager;
    private readonly MemberProfileStore _store;
    private readonly IPublishedUrlProvider _publishedUrlProvider;
    private readonly ProfileAvatarUrlResolver _avatarUrlResolver;
    private readonly IProfileSyncClient _profileSyncClient;
    private readonly GitHubProfileDefaultsService _gitHubDefaultsService;
    private readonly ProfileAccessService _profileAccessService;
    private readonly MvpBadgeService _mvpBadgeService;
    private readonly AccountProfileIdentityService _profileIdentityService;
    private readonly SeasonCardPanelService _seasonCardPanel;
    private readonly MemberAreaAccess _memberAreaAccess;

    public AccountPageController(
        ILogger<AccountPageController> logger,
        ICompositeViewEngine compositeViewEngine,
        IUmbracoContextAccessor umbracoContextAccessor,
        IMemberManager memberManager,
        MemberProfileStore store,
        IPublishedUrlProvider publishedUrlProvider,
        ProfileAvatarUrlResolver avatarUrlResolver,
        IProfileSyncClient profileSyncClient,
        GitHubProfileDefaultsService gitHubDefaultsService,
        ProfileAccessService profileAccessService,
        MvpBadgeService mvpBadgeService,
        AccountProfileIdentityService profileIdentityService,
        SeasonCardPanelService seasonCardPanel,
        MemberAreaAccess memberAreaAccess)
        : base(logger, compositeViewEngine, umbracoContextAccessor)
    {
        _memberManager = memberManager;
        _store = store;
        _publishedUrlProvider = publishedUrlProvider;
        _avatarUrlResolver = avatarUrlResolver;
        _profileSyncClient = profileSyncClient;
        _gitHubDefaultsService = gitHubDefaultsService;
        _profileAccessService = profileAccessService;
        _mvpBadgeService = mvpBadgeService;
        _profileIdentityService = profileIdentityService;
        _seasonCardPanel = seasonCardPanel;
        _memberAreaAccess = memberAreaAccess;
    }

    [NonAction]
    public sealed override IActionResult Index() => throw new NotImplementedException();

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        if (!_memberManager.IsLoggedIn())
            return Redirect("/");

        var currentPage = CurrentPage ?? throw new InvalidOperationException($"Cannot build view model as {nameof(CurrentPage)} is null.");
        var member = await _memberManager.GetCurrentMemberAsync();

        var handle = member?.UserName;

        // Signed up, but the member area isn't open to them yet (sign-in off on this site, not in Early access): show
        // that, with only signing out and deleting the account, and nothing that reads or builds their profile.
        if (!await _memberAreaAccess.IsOpenAsync(currentPage))
        {
            return CurrentTemplate(await NotOpenYetViewModelAsync(currentPage, member?.Key, handle, member?.Name, member?.Email, cancellationToken));
        }

        // Neither depends on the other's result (both only need handle/member.Key, resolved
        // above), so they run concurrently rather than as two serialized round-trips.
        var profileTask = member != null ? _store.GetByMemberKeyAsync(member.Key, cancellationToken) : Task.FromResult<MemberProfileEntity?>(null);
        var lastSyncedTask = handle != null ? _profileSyncClient.GetLastSyncedAtAsync(handle, cancellationToken) : Task.FromResult<DateTimeOffset?>(null);
        await Task.WhenAll(profileTask, lastSyncedTask);

        var profile = profileTask.Result;
        var onboardingCompleted = profile?.OnboardingStatus == OnboardingStatus.Completed;

        // If onboarding couldn't read the GitHub profile, copy its company and bio into the member's
        // own (still empty) headline and bio now. Runs once per member; a failure is logged, never thrown.
        if (onboardingCompleted && profile != null)
        {
            await _gitHubDefaultsService.BackfillFromGitHubOnceAsync(profile, cancellationToken);
        }

        var viewModel = new AccountPageViewModel(currentPage)
        {
            DisplayName = profile?.EffectiveDisplayName ?? member?.Name,
            GitHubHandle = handle,
            Email = member?.Email,
            AvatarUrl = handle != null ? _avatarUrlResolver.Resolve(profile?.AvatarMediaKey, handle) : null,
            OnboardingCompleted = onboardingCompleted,
            IsProfileVisible = profile?.IsProfileVisible ?? false,
            IsListedInDirectory = profile?.IsListedInDirectory ?? true,
            DirectoryUrl = currentPage.GetSingletonPage<CommunityDirectoryPage>()?.Url(_publishedUrlProvider),
            PrivacyPolicyAcceptedUtc = profile?.PrivacyPolicyAcceptedUtc,
            HasCustomAvatar = profile?.AvatarMediaKey.HasValue ?? false,
            Headline = profile?.Headline,
            Bio = profile?.Bio,
            CanChooseProfileDisplay = onboardingCompleted && await _profileAccessService.CanChooseProfileDisplayAsync(),
            CanAddActivity = onboardingCompleted && await _profileAccessService.CanAddActivityAsync(),
            CanMatchLinks = onboardingCompleted && await _profileAccessService.CanMatchLinksAsync(),
            HomeUrl = currentPage.Root().Url(_publishedUrlProvider),
        };

        if (onboardingCompleted && profile != null
            && currentPage.GetSingletonPage<CommunityProfilePage>() is { } profilePage)
        {
            // Absolute so the account page can show/copy the real link (scheme + host
            // included) rather than a relative path.
            viewModel.ProfileBaseUrl = $"{profilePage.Url(_publishedUrlProvider, mode: UrlMode.Absolute).TrimEnd('/')}/";
            viewModel.ProfileSlug = profile.Slug;
            viewModel.ProfileSlugNeedsChoosing = profile.SlugNeedsChoosing;
            viewModel.ProfileUrl = viewModel.ProfileBaseUrl + Uri.EscapeDataString(profile.Slug);
        }

        viewModel.LastSyncedAt = lastSyncedTask.Result;

        // The header previews the public profile, from the same data that page shows. Before onboarding is done there
        // is no profile yet, so it shows what we know: the name and photo.
        var header = onboardingCompleted && handle != null
            ? await _profileIdentityService.GetHeaderAsync(handle, cancellationToken)
            : null;
        viewModel.ProfileBadges = header?.Badges ?? [];
        viewModel.ProfileIdentity = header?.Identity ?? new ProfileIdentity(
            DisplayName: viewModel.DisplayName ?? handle ?? string.Empty,
            Headline: null,
            Bio: null,
            AvatarUrl: viewModel.AvatarUrl,
            Location: null,
            Pronouns: null,
            IsMvp: false,
            MvpYears: [],
            GitHubHandle: handle,
            YouTubeChannelUrl: null,
            SocialLinks: [],
            HasCustomAvatar: viewModel.HasCustomAvatar);

        var mvpBadgeYears = await _mvpBadgeService.GetDownloadableYearsAsync(handle, member?.Email, cancellationToken);
        var currentMvpYear = _mvpBadgeService.GetCurrentMvpYear();
        viewModel.MvpBadges = mvpBadgeYears
            .Select(year => new MvpBadgeDownload(
                year,
                OpenBadgesRoutes.MvpDownloadPath(year),
                OpenBadgesRoutes.MvpImagePath(year),
                IsCurrent: year == currentMvpYear))
            .ToList();

        // Only offered to a member with a finished profile, since the card is drawn from it.
        if (onboardingCompleted)
        {
            viewModel.SeasonCardPanel = await _seasonCardPanel.ForCurrentMemberAsync(currentPage, new Uri($"{Request.Scheme}://{Request.Host}/"), cancellationToken);
        }

        return CurrentTemplate(viewModel);
    }

    private async Task<AccountPageViewModel> NotOpenYetViewModelAsync(
        IPublishedContent currentPage, Guid? memberKey, string? handle, string? name, string? email, CancellationToken cancellationToken)
    {
        var profile = memberKey is { } key ? await _store.GetByMemberKeyAsync(key, cancellationToken) : null;
        var displayName = profile?.EffectiveDisplayName ?? name ?? handle;
        var avatarUrl = handle != null ? _avatarUrlResolver.Resolve(profile?.AvatarMediaKey, handle) : null;

        return new AccountPageViewModel(currentPage)
        {
            IsMemberAreaOpen = false,
            DisplayName = displayName,
            GitHubHandle = handle,
            Email = email,
            AvatarUrl = avatarUrl,
            PrivacyPolicyAcceptedUtc = profile?.PrivacyPolicyAcceptedUtc,
            HomeUrl = currentPage.Root().Url(_publishedUrlProvider),
            ProfileIdentity = new ProfileIdentity(
                DisplayName: displayName ?? string.Empty,
                Headline: null,
                Bio: null,
                AvatarUrl: avatarUrl,
                Location: null,
                Pronouns: null,
                IsMvp: false,
                MvpYears: [],
                GitHubHandle: handle,
                YouTubeChannelUrl: null,
                SocialLinks: [],
                HasCustomAvatar: profile?.AvatarMediaKey.HasValue ?? false),
        };
    }
}

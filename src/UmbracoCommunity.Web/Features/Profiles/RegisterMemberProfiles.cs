using Examine;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Cache;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Extensions;
using UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;
using UmbracoCommunity.Web.Features.Profiles.Data;
using UmbracoCommunity.Web.Features.Profiles.ForumBadges;
using UmbracoCommunity.Web.Features.Profiles.LinkPreviews;
using UmbracoCommunity.Web.Features.Profiles.Matching;
using UmbracoCommunity.Web.Features.WebBotAuth;
using UmbracoCommunity.Web.Routing;

namespace UmbracoCommunity.Web.Features.Profiles;

public sealed class RegisterMemberProfiles : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        builder.Services.AddDbContextFactory<MemberProfilesDbContext>((sp, options) =>
        {
            var connectionString = builder.Config["ConnectionStrings:umbracoDbDSN"];
            var providerName = builder.Config["ConnectionStrings:umbracoDbDSN_ProviderName"];

            if (providerName == "Microsoft.Data.Sqlite")
            {
                var env = sp.GetRequiredService<IWebHostEnvironment>();
                var dataDir = Path.Combine(env.ContentRootPath, "umbraco", "Data");
                var resolved = connectionString?.Replace("|DataDirectory|", dataDir);
                options.UseSqlite(resolved, sqlite =>
                    sqlite.MigrationsAssembly("UmbracoCommunity.Web"));
            }
            else
            {
                options.UseSqlServer(connectionString, sql =>
                {
                    sql.MigrationsAssembly("UmbracoCommunity.Web");
                    sql.EnableRetryOnFailure(
                        maxRetryCount: 3,
                        maxRetryDelay: TimeSpan.FromSeconds(5),
                        errorNumbersToAdd: null);
                });
            }

            options.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        });

        // Runs after Umbraco finishes booting — see MemberProfilesMigrationNotificationHandler
        // for why (mirrors BlockRestrictions' fix for the same fresh-install SQLite lock race,
        // issue #132).
        builder.AddNotificationAsyncHandler<UmbracoApplicationStartedNotification, MemberProfilesMigrationNotificationHandler>();

        builder.Services.AddScoped<MemberProfileStore>();
        builder.Services.AddScoped<ProfileMatchStore>();
        builder.Services.AddScoped<SocialPostJudgmentStore>();
        builder.Services.AddScoped<ICrossPostJudge, AiCrossPostJudge>();
        builder.Services.AddScoped<MemberActivityEntryStore>();
        builder.Services.AddScoped<ProfileActivityEntryService>();

        // Pictures members attach to activity they add by hand live in the media file system, like uploaded avatars.
        builder.Services.AddScoped(sp => new ProfileActivityImageStore(
            sp.GetRequiredService<MediaFileManager>().FileSystem,
            sp.GetRequiredService<ILogger<ProfileActivityImageStore>>()));
        builder.Services.AddScoped<ProfileAvatarUrlResolver>();
        builder.Services.AddScoped<AvatarUploadService>();
        builder.Services.AddScoped<IProfileDataProvider, MemberProfileDataProvider>();
        builder.Services.AddScoped<ProfileAccessService>();
        builder.Services.AddScoped<UmbracoCommunity.Web.Features.Members.MemberAreaAccess>();
        builder.Services.AddScoped<AccountProfileIdentityService>();
        builder.Services.AddScoped<VisibleProfilesService>();
        builder.Services.AddScoped<ProfileDirectory.ProfileDirectoryService>();
        // Profile links in rich text: RichTextLinks.RichTextProfileLinkValueConverter is found by type scanning.
        builder.Services.AddScoped<RichTextLinks.RichTextProfileLinkResolver>();
        builder.Services.AddScoped<RichTextLinks.RichTextProfilePickerService>();
        builder.Services.AddScoped<RichTextLinks.RichTextProfileLinkCheck>();
        builder.AddNotificationAsyncHandler<ContentSavingNotification, RichTextLinks.RichTextProfileLinkSaveWarningHandler>();
        builder.Services.AddExamineLuceneIndex(Search.CommunityProfilesIndex.IndexName);
        builder.Services.ConfigureOptions<Search.ConfigureCommunityProfilesIndexOptions>();
        builder.Services.AddScoped<Search.CommunityProfilesIndexer>();
        builder.Services.AddScoped<Search.ProfileSearchService>();
        builder.Services.AddRecurringBackgroundJob<Search.CommunityProfilesIndexJob>();
        // Everything asks the platform through PausableProfileSyncClient, which skips members who started over after
        // deleting their account (MemberProfileEntity.PlatformLookupPaused).
        builder.Services.AddScoped<PlatformProfileSyncClient>();
        builder.Services.AddScoped<IProfileSyncClient>(sp => new PausableProfileSyncClient(
            sp.GetRequiredService<PlatformProfileSyncClient>(),
            sp.GetRequiredService<MemberProfileStore>(),
            sp.GetRequiredService<ILogger<PausableProfileSyncClient>>()));
        builder.Services.Configure<ProfileActivityOptions>(builder.Config.GetSection(ProfileActivityOptions.SectionName));
        builder.Services.AddScoped<ProfileActivityService>();
        // The full activity history for the timeline is fetched in the background, a few members at a time (see ProfileHistory).
        builder.Services.AddSingleton<ProfileHistoryFillQueue>();
        builder.Services.AddHostedService<ProfileHistoryFillService>();
        builder.Services.Configure<ProfileMatchingOptions>(builder.Config.GetSection(ProfileMatchingOptions.SectionName));
        builder.Services.AddScoped<ProfileLinkMatchingService>();

        // NuGet's package index, to tell a package's first release and its major releases from routine ones.
        builder.Services.AddHttpClient<IPackageVersionLookup, NuGetVersionLookup>(client =>
        {
            client.BaseAddress = new Uri("https://api.nuget.org/");
            client.Timeout = TimeSpan.FromSeconds(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("UmbracoCommunitySite/1.0 (+https://community.umbraco.com)");
        });

        builder.Services.AddHttpClient<GitHubProfileClient>(client =>
        {
            client.BaseAddress = new Uri("https://api.github.com/");
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            client.DefaultRequestHeaders.UserAgent.ParseAdd("UmbracoCommunity/1.0");
        });
        builder.Services.AddScoped<GitHubProfileDefaultsService>();

        // A member's Umbraco forum badges, from the forum's public badge endpoint. The host is fixed here; only a
        // checked username goes into the path (see ForumProfileUrl).
        builder.Services.AddHttpClient<ForumBadgeClient>(client =>
        {
            client.BaseAddress = new Uri($"https://{ForumProfileUrl.Host}/");
            client.Timeout = TimeSpan.FromSeconds(4);
            client.MaxResponseContentBufferSize = 2_000_000;
            client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.UserAgent.ParseAdd("UmbracoCommunitySite/1.0 (+https://community.umbraco.com)");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        builder.Services.AddScoped<ForumBadgeService>();
        builder.Services.AddScoped<ProfileAutoOnboardingService>();
        builder.Services.AddScoped<DeletedAccountStore>();
        builder.Services.AddScoped<AccountDeletionService>();

        // Accounts moderators blocked: a small cached list, read by sign-in, the member area and every profile listing.
        builder.Services.AddScoped<BlockedAccountStore>();
        builder.Services.AddSingleton<Blocking.IBlockedAccounts, Blocking.BlockedAccounts>();
        builder.Services.AddScoped<Blocking.BlockedAccountService>();

        // Fetches member-supplied link pages: no automatic redirects (the service follows them, re-checking each
        // hop) and connections restricted to public addresses. Requests carry our verified-bot identity (user agent
        // and Web Bot Auth signature), so sites behind Cloudflare don't turn the Azure address away.
        builder.Services.AddHttpClient<LinkPreviewHttpClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(WebBotAuthIdentity.UserAgent);
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = PublicNetworkGuard.ConnectToPublicAddressAsync,
        }).AddHttpMessageHandler<WebBotAuthSigningHandler>();
        builder.Services.AddScoped<LinkPreviewService>();

        // A link that couldn't be loaded when it was added gets another try once a day.
        builder.Services.AddRecurringBackgroundJob<LinkPreviewRecheckJob>();
        builder.Services.AddScoped<ProfileTimelinePreviewStore>();

        // Copies of timeline preview pictures live in the media file system, like uploaded avatars.
        builder.Services.AddScoped(sp => new ProfileTimelineImageStore(
            sp.GetRequiredService<MediaFileManager>().FileSystem,
            sp.GetRequiredService<LinkPreviewHttpClient>(),
            sp.GetRequiredService<AppCaches>(),
            sp.GetRequiredService<ILogger<ProfileTimelineImageStore>>()));
        builder.Services.AddScoped<ProfileTimelinePreviewService>();

        // Fills in the add-activity form from the page behind the link; the throttle on its page reads is per server.
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<ProfileActivityLinkLookupThrottle>();
        builder.Services.AddScoped<ProfileActivityLinkLookupService>();

        // The community activity feed: filled every half hour on the publisher, read with today's visibility rules.
        builder.Services.AddScoped<Feed.ProfileFeedStore>();
        builder.Services.AddSingleton<Feed.ProfileFeedRowCache>();
        builder.Services.AddScoped<Feed.ProfileFeedService>();
        builder.Services.AddScoped<Feed.CommunityActivityPictureService>();
        builder.Services.AddScoped<Feed.ProfileRecencyService>();
        builder.Services.AddRecurringBackgroundJob<Feed.ProfileFeedJob>();

        // Append so built-in content finders match first. Ours only fires under the tenant's
        // Community Profile page for a plausible-handle trailing segment (e.g. /community/profiles/octocat).
        builder.ContentFinders().Append<CommunityProfileContentFinder>();
    }
}

using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Api.Common.OpenApi;
using Umbraco.Cms.Api.Management.OpenApi;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using UmbracoCommunity.ProfileMatchReview.Api;
using UmbracoCommunity.ProfileMatchReview.CommunityStats;

namespace UmbracoCommunity.ProfileMatchReview;

public sealed class RegisterProfileMatchReview : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        // OpenAPI document for the backoffice management API (same shape as the other backoffice packages).
        builder.AddBackOfficeOpenApiDocument(ProfileMatchReviewApiConstants.ApiName, doc => doc
            .WithTitle("Umbraco Community Profile Match Review Backoffice API")
            .WithBackOfficeAuthentication());

        // Community stats dashboard. The teammate cache is shared by all requests, so its lookups are limited site-wide.
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<ITeammateLookup, PlatformTeammateLookup>();
        builder.Services.AddSingleton<TeammateStatusCache>();
        builder.Services.AddScoped<IHqMemberGroupReader, ExternalMemberHqGroupReader>();
        builder.Services.AddScoped<ICommunityProfilePageUrl, CommunityProfilePageUrl>();
        builder.Services.AddScoped<CommunityStatsStore>();
        builder.Services.AddScoped<CommunityStatsService>();
    }
}

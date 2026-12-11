using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using UmbracoCommunity.Web.Features.Profiles;
using UmbracoCommunity.Web.Features.SeasonCards.Data;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Registers the season cards. Everything is registered whether or not <see cref="SeasonCardOptions.Enabled"/> is on;
/// the switch is read on each request, so with it off the account page, share page, image and API all act as if the
/// feature didn't exist.
/// </summary>
[ComposeAfter(typeof(RegisterMemberProfiles))]
public sealed class RegisterSeasonCards : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        builder.Services.Configure<SeasonCardOptions>(builder.Config.GetSection(SeasonCardOptions.SectionName));
        builder.Services.TryAddSingleton(TimeProvider.System);

        builder.Services.AddScoped<SeasonCardStore>();
        builder.Services.AddScoped<SeasonCardAccessService>();
        builder.Services.AddScoped<ISeasonCardProfileSource, SeasonCardProfileSource>();
        builder.Services.AddScoped<ISeasonCardProfileLookup, SeasonCardProfileLookup>();
        builder.Services.AddSingleton<ISeasonCardAnimalGroupPicker>(new RandomSeasonCardAnimalGroupPicker());
        builder.Services.AddScoped<ISeasonCardGenerator, AiSeasonCardGenerator>();
        builder.Services.AddScoped<SeasonCardService>();
        builder.Services.AddScoped<SeasonCardTenant>();
        builder.Services.AddScoped<SeasonCardPanelService>();
        builder.Services.AddScoped<SeasonCardInvitations>();

        // After the profile finder: ours only fires for {tenant root}/wrapped/{share id}.
        builder.ContentFinders().Append<SeasonCardContentFinder>();
    }
}

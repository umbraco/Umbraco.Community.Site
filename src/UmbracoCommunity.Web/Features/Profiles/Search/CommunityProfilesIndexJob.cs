using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Infrastructure.BackgroundJobs;

namespace UmbracoCommunity.Web.Features.Profiles.Search;

/// <summary>
/// Rebuilds <see cref="CommunityProfilesIndex"/> shortly after start-up and then every <see cref="RebuildPeriod"/>, on
/// <b>every</b> server: Examine indexes are local, and a change only updates the index of the server it happened on, so
/// this is how the others pick up a new name or a newly shown profile. Hiding and deleting take effect at once
/// everywhere anyway, as search checks every hit against the database.
/// </summary>
public sealed class CommunityProfilesIndexJob(IRuntimeState runtimeState, IServiceScopeFactory scopeFactory)
    : RecurringBackgroundJobBase(RebuildPeriod)
{
    /// <summary>How long a change can take to show in search on another server.</summary>
    public static readonly TimeSpan RebuildPeriod = TimeSpan.FromMinutes(10);

    private static readonly ServerRole[] AllServerRoles =
        [ServerRole.Unknown, ServerRole.Single, ServerRole.SchedulingPublisher, ServerRole.Subscriber];

    public override TimeSpan Delay => TimeSpan.FromSeconds(20);

    public override ServerRole[] ServerRoles => AllServerRoles;

    public override async Task RunJobAsync(CancellationToken cancellationToken)
    {
        if (runtimeState.Level != RuntimeLevel.Run)
        {
            return;
        }

        using var scope = scopeFactory.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CommunityProfilesIndexer>().RebuildAsync(cancellationToken);
    }
}

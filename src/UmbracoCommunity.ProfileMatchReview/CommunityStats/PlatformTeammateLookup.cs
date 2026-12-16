using Microsoft.Extensions.DependencyInjection;
using UmbracoCommunity.Web.Features.Profiles;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// <see cref="ITeammateLookup"/> through the site's <see cref="IProfileSyncClient"/> (so paused handles count as "not a
/// teammate", as on sign-in in <c>EarlyAccessLoginHandler</c>). Each lookup gets its own DI scope, as it may outlive the
/// request that asked for it.
/// </summary>
public sealed class PlatformTeammateLookup : ITeammateLookup
{
    private readonly IServiceScopeFactory _scopeFactory;

    public PlatformTeammateLookup(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<bool> IsTeammateAsync(string handle, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var syncClient = scope.ServiceProvider.GetRequiredService<IProfileSyncClient>();
        var profile = await syncClient.FindProfileAsync(handle, ct);
        return profile?.IsTeammate == true;
    }
}

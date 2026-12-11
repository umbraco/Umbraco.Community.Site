using Microsoft.Extensions.Logging;
using Umbraco.AI.Core.Models;
using Umbraco.AI.Core.Profiles;
using Umbraco.Cms.Core.Cache;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Looks up the chat profile with alias <see cref="SeasonCardPrompt.ProfileAlias"/> through Umbraco.AI's
/// <see cref="IAIProfileService.GetProfileByAliasAsync"/>, so the card generator only names a profile that exists. The
/// answer (found or not) is kept in the runtime cache for <see cref="CacheDuration"/>, so a profile made or deleted in
/// the backoffice is picked up within that time, without a restart. A failed lookup is logged and means "use the default
/// chat profile"; it isn't cached, so the next card asks again.
/// </summary>
public sealed class SeasonCardProfileLookup : ISeasonCardProfileLookup
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(1);

    private const string CacheKey = "SeasonCard:profileAlias";

    // Cached when there is no such profile, as the runtime cache can't tell a stored null from a missing entry.
    private const string NoProfile = "";

    private readonly IAIProfileService _profileService;
    private readonly AppCaches _appCaches;
    private readonly ILogger<SeasonCardProfileLookup> _logger;

    public SeasonCardProfileLookup(IAIProfileService profileService, AppCaches appCaches, ILogger<SeasonCardProfileLookup> logger)
    {
        _profileService = profileService;
        _appCaches = appCaches;
        _logger = logger;
    }

    public async Task<string?> GetProfileAliasAsync(CancellationToken cancellationToken)
    {
        if (_appCaches.RuntimeCache.Get(CacheKey) is string cached)
        {
            return cached.Length == 0 ? null : cached;
        }

        string? alias;
        try
        {
            var profile = await _profileService.GetProfileByAliasAsync(SeasonCardPrompt.ProfileAlias, cancellationToken);
            alias = profile is { Capability: AICapability.Chat } ? SeasonCardPrompt.ProfileAlias : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not look up the season card AI profile {ProfileAlias}; using the default chat profile", SeasonCardPrompt.ProfileAlias);
            return null;
        }

        _appCaches.RuntimeCache.Insert(CacheKey, () => alias ?? NoProfile, CacheDuration);
        return alias;
    }
}

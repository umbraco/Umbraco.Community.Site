using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Cms.Core.Security;

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Works out, for the current request, whether the feature is on and which season (if any) a member may make and see
/// their cards for (see <see cref="SeasonCardSeason.AvailableSeasonYear"/>). Today's date comes from the registered
/// <see cref="TimeProvider"/>, read in <see cref="SeasonCardOptions.TimeZone"/>.
/// </summary>
public sealed class SeasonCardAccessService
{
    private readonly IOptionsMonitor<SeasonCardOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly IMemberManager _memberManager;
    private readonly ILogger<SeasonCardAccessService> _logger;

    public SeasonCardAccessService(
        IOptionsMonitor<SeasonCardOptions> options,
        TimeProvider timeProvider,
        IMemberManager memberManager,
        ILogger<SeasonCardAccessService> logger)
    {
        _options = options;
        _timeProvider = timeProvider;
        _memberManager = memberManager;
        _logger = logger;
    }

    /// <summary>The master switch, <see cref="SeasonCardOptions.Enabled"/>.</summary>
    public bool IsEnabled => _options.CurrentValue.Enabled;

    /// <summary>Today in the season's time zone.</summary>
    public DateOnly Today()
    {
        var now = _timeProvider.GetUtcNow();
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(_options.CurrentValue.TimeZone);
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return DateOnly.FromDateTime(now.UtcDateTime);
        }
    }

    /// <summary>
    /// The season running today for everyone, or null when the feature is off or today is outside every season. Unlike
    /// <see cref="GetAvailableSeasonYearAsync"/> there is no late access: it is for visitors who aren't signed in.
    /// </summary>
    public int? CurrentSeasonYear()
    {
        var options = _options.CurrentValue;
        return options.Enabled ? SeasonCardSeason.SeasonYearFor(Today(), options) : null;
    }

    /// <summary>
    /// The season the member may create or see a card for, or null when they may not (feature off, outside the season
    /// and not in the late-access group).
    /// </summary>
    public async Task<int?> GetAvailableSeasonYearAsync(MemberIdentityUser? member)
    {
        var options = _options.CurrentValue;
        if (!options.Enabled || member == null)
        {
            return null;
        }

        var today = Today();
        if (SeasonCardSeason.SeasonYearFor(today, options) is { } current)
        {
            return current;
        }

        return SeasonCardSeason.AvailableSeasonYear(options, today, await IsInLateAccessGroupAsync(member, options));
    }

    // Deliberately GetRolesAsync, not IMemberManager.IsMemberAuthorizedAsync: the latter int.Parse()s the identity id,
    // which is a GUID for external members (see ProfileAccessService).
    private async Task<bool> IsInLateAccessGroupAsync(MemberIdentityUser member, SeasonCardOptions options)
    {
        try
        {
            var roles = await _memberManager.GetRolesAsync(member);
            return roles.Contains(options.LateAccessGroupName, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the groups of member {MemberKey}; not giving late season card access", member.Key);
            return false;
        }
    }
}

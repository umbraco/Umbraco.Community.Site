namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// The season window: from <see cref="SeasonCardOptions.StartMonth"/>/<see cref="SeasonCardOptions.StartDay"/> to
/// <see cref="SeasonCardOptions.EndMonth"/>/<see cref="SeasonCardOptions.EndDay"/>, both inclusive. A season is named
/// after the year it starts in, so with the defaults (1 December to 31 January) 20 January 2027 is in season 2026.
/// Pure, so it can be tested without a clock.
/// </summary>
public static class SeasonCardSeason
{
    /// <summary>The season <paramref name="today"/> falls in, or null when it is outside every season.</summary>
    public static int? SeasonYearFor(DateOnly today, SeasonCardOptions options)
    {
        var start = Date(today.Year, options.StartMonth, options.StartDay);
        var end = Date(today.Year, options.EndMonth, options.EndDay);

        if (!WrapsYear(options))
        {
            return today >= start && today <= end ? today.Year : null;
        }

        if (today >= start)
        {
            return today.Year;
        }

        return today <= end ? today.Year - 1 : null;
    }

    /// <summary>The latest season that has started on or before <paramref name="today"/> (it may already have ended).</summary>
    public static int LatestSeasonYear(DateOnly today, SeasonCardOptions options) =>
        today >= Date(today.Year, options.StartMonth, options.StartDay) ? today.Year : today.Year - 1;

    /// <summary>
    /// The season a member may create or see a card for today: the current one while the feature is on and a season
    /// is running; outside the season, the latest one for a member of the late-access group; otherwise null.
    /// </summary>
    public static int? AvailableSeasonYear(SeasonCardOptions options, DateOnly today, bool isInLateAccessGroup)
    {
        if (!options.Enabled)
        {
            return null;
        }

        if (SeasonYearFor(today, options) is { } current)
        {
            return current;
        }

        return isInLateAccessGroup ? LatestSeasonYear(today, options) : null;
    }

    // The season crosses New Year when it ends earlier in the calendar than it starts.
    private static bool WrapsYear(SeasonCardOptions options) =>
        (options.EndMonth, options.EndDay).CompareTo((options.StartMonth, options.StartDay)) < 0;

    // Clamped, so a configured 29 February or 31 April still gives a date.
    private static DateOnly Date(int year, int month, int day)
    {
        month = Math.Clamp(month, 1, 12);
        return new DateOnly(year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(year, month)));
    }
}

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>The words around a card that are the same everywhere it appears.</summary>
public static class SeasonCardText
{
    /// <summary>The name of a member's cards for a season, shown to people as Umbraco Wrapped with the year it wraps up.</summary>
    /// <remarks>
    /// A season is named after the year it starts in (<see cref="SeasonCardSeason"/>): with the default season,
    /// 1 December 2026 to 31 January 2027, that is 2026, the year being wrapped.
    /// </remarks>
    public static string WrappedName(int seasonYear) => $"Umbraco Wrapped {seasonYear}";

    /// <summary>The heading of a card's share page.</summary>
    public static string ShareHeading(string displayName, int seasonYear) => $"{displayName}'s {WrappedName(seasonYear)}";

    /// <summary>The title of a card's share page and share previews.</summary>
    public static string ShareTitle(string displayName, int seasonYear, string animalName) =>
        $"{ShareHeading(displayName, seasonYear)}: {animalName}";
}

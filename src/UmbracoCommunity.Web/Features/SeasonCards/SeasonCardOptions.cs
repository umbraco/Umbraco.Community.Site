namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Settings for the season cards (section <c>SeasonCard</c>). Every value has a code default and none of them is in a
/// committed settings file: the season dates decide when members can make cards.
/// </summary>
public sealed class SeasonCardOptions
{
    public const string SectionName = "SeasonCard";

    public const int DefaultMaxCardsPerSeason = 3;

    public const int DefaultGenerationTimeoutSeconds = 100;

    /// <summary>
    /// The emergency off switch, on by default. Set <c>SeasonCard__Enabled=false</c> on an environment to switch the
    /// feature off without a deploy: the account page shows no season card, the share page and image are not found
    /// and the API answers 404, so the site behaves as if the feature did not exist.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The month the season starts (default December).</summary>
    public int StartMonth { get; set; } = 12;

    /// <summary>The first day of the season in <see cref="StartMonth"/> (default the 1st).</summary>
    public int StartDay { get; set; } = 1;

    /// <summary>The month the season ends, inclusive (default January, so the season runs into the next year).</summary>
    public int EndMonth { get; set; } = 1;

    /// <summary>The last day of the season in <see cref="EndMonth"/>, inclusive (default the 31st).</summary>
    public int EndDay { get; set; } = 31;

    /// <summary>The time zone the season's dates are read in. Falls back to UTC when it is not known on the server.</summary>
    public string TimeZone { get; set; } = "Europe/Copenhagen";

    /// <summary>
    /// The backoffice member group whose members may make and see their cards outside the season (late
    /// joiners). They get the cards of the latest season that has started.
    /// </summary>
    public string LateAccessGroupName { get; set; } = "Season card access";

    /// <summary>
    /// How many cards a member can make per season (default 3). Once they have made them all they are done for the
    /// season: cards are never replaced or removed.
    /// </summary>
    public int MaxCardsPerSeason { get; set; } = DefaultMaxCardsPerSeason;

    /// <summary>
    /// The shortest time, in minutes, between two cards of the same member (default 10), so a double click or a quick
    /// succession of requests doesn't use up their cards or the model. 0 switches the limit off.
    /// </summary>
    public int NewCardIntervalMinutes { get; set; } = 10;

    /// <summary>
    /// How long, in seconds, one model call may take before it is given up and tried once more (default 100). Calls
    /// measured at up to about a minute (Opus 5.5 around 45 to 55 seconds), and two attempts must fit inside the ~230
    /// second request limit of Azure's front end.
    /// </summary>
    public int GenerationTimeoutSeconds { get; set; } = DefaultGenerationTimeoutSeconds;
}

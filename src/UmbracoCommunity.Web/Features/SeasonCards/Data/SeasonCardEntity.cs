namespace UmbracoCommunity.Web.Features.SeasonCards.Data;

/// <summary>
/// One of a member's season cards: up to <see cref="SeasonCardOptions.MaxCardsPerSeason"/> per <see cref="MemberKey"/>
/// and <see cref="SeasonYear"/>, numbered 1, 2, 3 in the order they were made (<see cref="Number"/>, unique per member
/// and season). A card is never changed or removed once made, only deleted with the member's account. What is stored is
/// exactly what is shown and shared. Kept in <c>MemberProfilesDbContext</c>.
/// </summary>
public class SeasonCardEntity
{
    public const int MaxAnimalNameLength = 60;
    public const int MaxAnimalKindLength = 40;
    public const int MaxReasonLength = 200;
    public const int MaxShareIdLength = 32;
    public const int MaxStoryLength = 600;

    public int Id { get; set; }

    /// <summary>The member's key. Never shown or put in a link.</summary>
    public Guid MemberKey { get; set; }

    /// <summary>The season, named after the year it starts in (see <see cref="SeasonCardSeason"/>).</summary>
    public int SeasonYear { get; set; }

    /// <summary>
    /// The card's place in the member's cards for the season, from 1, in the order they were made. Unique per member and
    /// season, so two servers making a card at the same moment can't both take the same place.
    /// </summary>
    public int Number { get; set; }

    public string AnimalName { get; set; } = string.Empty;

    /// <summary>
    /// The kind of animal (one of <see cref="SeasonCardAnimalKinds.All"/>), as the model gave it. Null on cards made
    /// before kinds were stored, or when the model's answer wasn't one of them.
    /// </summary>
    public string? AnimalKind { get; set; }

    public string Reason { get; set; } = string.Empty;

    /// <summary>
    /// A few personal sentences about the member, under the reason. Plain text. Null on cards made before there were
    /// stories, which show without one.
    /// </summary>
    public string? Story { get; set; }

    /// <summary>The sanitised SVG (see <see cref="Svg.SeasonCardSvgSanitizer"/>), never the model's own text.</summary>
    public string Svg { get; set; } = string.Empty;

    /// <summary>The unguessable token in the card's public link (<c>/wrapped/{ShareId}</c>).</summary>
    public string ShareId { get; set; } = string.Empty;

    /// <summary>When the card was made.</summary>
    public DateTime CreatedUtc { get; set; }
}

namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// The everyday kinds of animal a card's animal is sorted into (<see cref="Data.SeasonCardEntity.AnimalKind"/>): the
/// model picks one of these with the animal, and the Community stats dashboard groups cards by it (a card without one
/// shows under "Unknown"). Renaming a kind leaves stored cards on the old name, so add rather than rename.
/// </summary>
public static class SeasonCardAnimalKinds
{
    public static IReadOnlyList<string> All { get; } =
    [
        "Bird",
        "Cat family",
        "Dog family",
        "Bear",
        "Primate",
        "Rodent and rabbit",
        "Weasel family",
        "Hoofed animal",
        "Marsupial",
        "Sea mammal",
        "Other mammal",
        "Reptile",
        "Amphibian",
        "Fish",
        "Insect",
        "Spider and scorpion",
        "Other small creature",
        "Sea creature",
    ];

    /// <summary>The kind as written in <see cref="All"/> (matched trimmed, ignoring case), or null when it isn't one.</summary>
    public static string? Normalize(string? kind)
    {
        var trimmed = kind?.Trim();
        return string.IsNullOrEmpty(trimmed)
            ? null
            : All.FirstOrDefault(k => string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}

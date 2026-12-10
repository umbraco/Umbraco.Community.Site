namespace UmbracoCommunity.Web.Features.SeasonCards;

/// <summary>
/// Broad groups of animals, one of which is picked at random for each card and suggested to the model
/// (<see cref="SeasonCardPromptInput.AnimalGroup"/>), so cards vary across members: left to itself, the model gives
/// profiles about community and meetups much the same few animals.
/// </summary>
public static class SeasonCardAnimalGroups
{
    public static IReadOnlyList<string> All { get; } =
    [
        "birds of prey",
        "songbirds",
        "seabirds and waders",
        "sea creatures",
        "freshwater animals",
        "insects and other small creatures",
        "reptiles and amphibians",
        "big cats",
        "forest mammals",
        "mountain animals",
        "Arctic and Antarctic animals",
        "savannah animals",
        "rainforest animals",
        "desert animals",
        "farm animals",
        "animals of Australia",
        "animals of Asia",
        "animals of South America",
    ];
}

/// <summary>Picks the animal group suggested for a card. Random in the app; tests pass their own.</summary>
public interface ISeasonCardAnimalGroupPicker
{
    /// <summary>One of <see cref="SeasonCardAnimalGroups.All"/>.</summary>
    string Pick();
}

/// <inheritdoc />
public sealed class RandomSeasonCardAnimalGroupPicker : ISeasonCardAnimalGroupPicker
{
    private readonly Random _random;

    public RandomSeasonCardAnimalGroupPicker()
        : this(Random.Shared)
    {
    }

    public RandomSeasonCardAnimalGroupPicker(Random random)
    {
        _random = random;
    }

    public string Pick() => SeasonCardAnimalGroups.All[_random.Next(SeasonCardAnimalGroups.All.Count)];
}

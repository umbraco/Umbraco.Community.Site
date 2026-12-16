using UmbracoCommunity.Web.Features.SeasonCards;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.SeasonCards;

/// <summary>The kinds of animal a Wrapped card can have.</summary>
public class SeasonCardAnimalKindsTests
{
    [Theory]
    [InlineData("Bird", "Bird")]
    [InlineData(" sea MAMMAL ", "Sea mammal")]
    [InlineData("Dinosaur", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_gives_the_kind_as_listed_or_null(string? kind, string? expected)
    {
        Assert.Equal(expected, SeasonCardAnimalKinds.Normalize(kind));
    }

    [Fact]
    public void Kinds_fit_the_column()
    {
        Assert.All(SeasonCardAnimalKinds.All, kind => Assert.True(kind.Length <= UmbracoCommunity.Web.Features.SeasonCards.Data.SeasonCardEntity.MaxAnimalKindLength));
        Assert.Equal(SeasonCardAnimalKinds.All.Count, SeasonCardAnimalKinds.All.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}

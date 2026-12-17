using UmbracoCommunity.Web.Models.PublishedModels;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Maps;

public class MapBlockTests
{
    [Theory]
    [InlineData("Øksnehallen", "oeksnehallen")]
    [InlineData("Ærø Café", "aeroe-cafe")]
    [InlineData("Copenhagen Central Station", "copenhagen-central-station")]
    [InlineData("Tivoli Gårdene", "tivoli-gaardene")]
    public void Makes_readable_slugs_from_danish_names(string name, string expected)
    {
        Assert.Equal(expected, MapBlock.ToSlug(name));
    }

    [Fact]
    public void Numbers_repeated_names_and_falls_back_for_empty_ones()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);

        Assert.Equal("warpigs", MapBlock.UniqueSlug("Warpigs", used));
        Assert.Equal("warpigs-2", MapBlock.UniqueSlug("Warpigs", used));
        Assert.Equal("place", MapBlock.UniqueSlug("!!!", used));
        Assert.Equal("place-2", MapBlock.UniqueSlug(null, used));
    }

    [Theory]
    [InlineData(1, "01")]
    [InlineData(12, "12")]
    public void Pads_numbers_to_two_digits(int number, string expected)
    {
        Assert.Equal(expected, MapBlock.Pad(number));
    }
}

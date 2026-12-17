using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using UmbracoCommunity.Web.Features.Maps;
using Xunit;

namespace UmbracoCommunity.Web.Tests.Features.Maps;

public class MapLocationValueTests
{
    private static readonly MapLocationValidator Validator = new();

    private static bool IsAccepted(object? value) => !Validator.Validate(value, null, null, null!).Any();

    [Fact]
    public void Reads_a_stored_json_string()
    {
        var value = MapLocationValue.TryParse("""{"lat":55.3959,"lng":10.3883}""");

        Assert.Equal(55.3959, value?.Lat);
        Assert.Equal(10.3883, value?.Lng);
    }

    [Fact]
    public void Reads_a_posted_json_node_and_element()
    {
        Assert.Equal(55.1, MapLocationValue.TryParse(JsonNode.Parse("""{"lat":55.1,"lng":10.2}"""))?.Lat);
        Assert.Equal(10.2, MapLocationValue.TryParse(JsonDocument.Parse("""{"lat":55.1,"lng":10.2}""").RootElement)?.Lng);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void Returns_null_for_anything_else(string source)
    {
        Assert.Null(MapLocationValue.TryParse(source));
    }

    [Fact]
    public void Rounds_to_six_decimals()
    {
        var value = new MapLocationValue { Lat = 55.39591234, Lng = 10.38834567 }.Rounded();

        Assert.Equal(55.395912, value.Lat);
        Assert.Equal(10.388346, value.Lng);
    }

    [Fact]
    public void Writes_only_lat_and_lng()
    {
        Assert.Equal("""{"lat":55.6697,"lng":12.5606}""", new MapLocationValue { Lat = 55.6697, Lng = 12.5606 }.ToJson());
    }

    [Theory]
    [InlineData("""{"lat":55.3959,"lng":10.3883}""")]
    [InlineData("""{"lat":-90,"lng":180}""")]
    [InlineData("""{}""")]
    [InlineData("")]
    [InlineData(null)]
    public void Accepts_valid_or_empty_values(string? value)
    {
        Assert.True(IsAccepted(value));
    }

    [Theory]
    [InlineData("""{"lat":91,"lng":10}""")]
    [InlineData("""{"lat":55,"lng":-181}""")]
    [InlineData("""{"lat":55}""")]
    [InlineData("garbage")]
    public void Refuses_invalid_values(string value)
    {
        Assert.False(IsAccepted(value));
    }

    [Fact]
    public void Converts_only_valid_values_to_a_point()
    {
        Assert.Equal(new MapPoint(55.3959, 10.3883), MapLocationValueConverter.ToPoint(new MapLocationValue { Lat = 55.3959, Lng = 10.3883 }));
        Assert.Null(MapLocationValueConverter.ToPoint(new MapLocationValue { Lat = 55.3959 }));
        Assert.Null(MapLocationValueConverter.ToPoint(null));
    }

    [Fact]
    public void Builds_a_directions_link_whatever_the_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("da-DK");

            Assert.Equal(
                "https://www.google.com/maps/dir/?api=1&destination=55.3959,10.3883",
                new MapPoint(55.3959, 10.3883).GoogleDirectionsUrl);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}

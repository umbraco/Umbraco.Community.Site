using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace UmbracoCommunity.Web.Features.Maps;

/// <summary>What the Map location picker stores: a point in WGS 84 degrees.</summary>
public sealed class MapLocationValue
{
    public const int Decimals = 6;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public double? Lat { get; set; }

    public double? Lng { get; set; }

    [JsonIgnore]
    public bool IsEmpty => Lat is null && Lng is null;

    [JsonIgnore]
    public bool IsValid => Lat is >= -90 and <= 90 && Lng is >= -180 and <= 180;

    /// <summary>Rounded to <see cref="Decimals"/> places (about 10 cm), which is all a pin needs.</summary>
    public MapLocationValue Rounded() => new()
    {
        Lat = Lat is { } lat ? Math.Round(lat, Decimals) : null,
        Lng = Lng is { } lng ? Math.Round(lng, Decimals) : null,
    };

    /// <summary>Reads a stored or posted value, which arrives as a JSON string, a JSON node or element, or already deserialised.</summary>
    public static MapLocationValue? TryParse(object? source)
    {
        try
        {
            return source switch
            {
                null => null,
                MapLocationValue value => value,
                string json when string.IsNullOrWhiteSpace(json) => null,
                string json => JsonSerializer.Deserialize<MapLocationValue>(json, JsonOptions),
                JsonElement element when element.ValueKind == JsonValueKind.Object => element.Deserialize<MapLocationValue>(JsonOptions),
                JsonObject node => node.Deserialize<MapLocationValue>(JsonOptions),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

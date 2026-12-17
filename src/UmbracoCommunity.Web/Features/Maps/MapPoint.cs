using System.Globalization;

namespace UmbracoCommunity.Web.Features.Maps;

/// <summary>A place picked with the Map location picker.</summary>
public sealed record MapPoint(double Latitude, double Longitude)
{
    /// <summary>Google Maps directions to the point. Nothing loads from Google until the visitor follows it.</summary>
    public string GoogleDirectionsUrl => $"https://www.google.com/maps/dir/?api=1&destination={Coordinates}";

    /// <summary>"lat,lng" with a dot as the decimal separator, whatever the culture.</summary>
    public string Coordinates => string.Create(CultureInfo.InvariantCulture, $"{Latitude},{Longitude}");
}

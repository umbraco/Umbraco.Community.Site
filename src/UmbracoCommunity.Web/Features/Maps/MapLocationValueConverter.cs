using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PropertyEditors;

namespace UmbracoCommunity.Web.Features.Maps;

public sealed class MapLocationValueConverter : PropertyValueConverterBase
{
    public override bool IsConverter(IPublishedPropertyType propertyType)
        => propertyType.EditorAlias == MapLocationPropertyEditor.EditorAlias;

    public override Type GetPropertyValueType(IPublishedPropertyType propertyType) => typeof(MapPoint);

    public override PropertyCacheLevel GetPropertyCacheLevel(IPublishedPropertyType propertyType) => PropertyCacheLevel.Element;

    public override bool? IsValue(object? value, PropertyValueLevel level)
        => level == PropertyValueLevel.Source ? MapLocationValue.TryParse(value)?.IsValid == true : value is not null;

    public override object? ConvertSourceToIntermediate(IPublishedElement owner, IPublishedPropertyType propertyType, object? source, bool preview)
        => ToPoint(MapLocationValue.TryParse(source));

    public static MapPoint? ToPoint(MapLocationValue? value)
        => value is { IsValid: true, Lat: { } lat, Lng: { } lng } ? new MapPoint(lat, lng) : null;
}

using System.ComponentModel.DataAnnotations;
using Umbraco.Cms.Core.IO;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.Editors;
using Umbraco.Cms.Core.Models.Validation;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core.Strings;

namespace UmbracoCommunity.Web.Features.Maps;

/// <summary>Schema for the Map location picker. Stores <see cref="MapLocationValue"/> as JSON.</summary>
[DataEditor(EditorAlias, ValueType = ValueTypes.Json, ValueEditorIsReusable = true)]
public sealed class MapLocationPropertyEditor : DataEditor
{
    public const string EditorAlias = "UmbracoCommunity.MapLocation";

    public MapLocationPropertyEditor(IDataValueEditorFactory dataValueEditorFactory)
        : base(dataValueEditorFactory)
        => SupportsReadOnly = true;

    protected override IDataValueEditor CreateValueEditor()
        => DataValueEditorFactory.Create<MapLocationValueEditor>(Attribute!);
}

public sealed class MapLocationValueEditor : DataValueEditor
{
    public MapLocationValueEditor(
        IShortStringHelper shortStringHelper,
        IJsonSerializer jsonSerializer,
        IIOHelper ioHelper,
        DataEditorAttribute attribute)
        : base(shortStringHelper, jsonSerializer, ioHelper, attribute)
        => Validators.Add(new MapLocationValidator());

    public override object? FromEditor(ContentPropertyData editorValue, object? currentValue)
        => MapLocationValue.TryParse(editorValue.Value) is { IsEmpty: false } value ? value.Rounded().ToJson() : null;
}

public sealed class MapLocationValidator : IValueValidator
{
    public const string InvalidMessage = "That isn't a valid point. Paste a Google Maps link or coordinates, or click the map.";

    public IEnumerable<ValidationResult> Validate(object? value, string? valueType, object? dataTypeConfiguration, PropertyValidationContext validationContext)
    {
        if (value is null || value is string text && string.IsNullOrWhiteSpace(text))
        {
            yield break;
        }

        if (MapLocationValue.TryParse(value) is not { } location || (!location.IsEmpty && !location.IsValid))
        {
            yield return new ValidationResult(InvalidMessage, ["value"]);
        }
    }
}

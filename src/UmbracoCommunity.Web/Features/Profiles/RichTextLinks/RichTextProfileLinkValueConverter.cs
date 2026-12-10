using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Community.BlockPreview.Extensions;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.PropertyEditors.ValueConverters;
using Umbraco.Cms.Core.Strings;

namespace UmbracoCommunity.Web.Features.Profiles.RichTextLinks;

/// <summary>
/// Umbraco's rich text value converter plus profile links (<see cref="RichTextProfileLinks"/>), so every rich text
/// property gets them, in pages and blocks alike, without the views doing anything.
/// </summary>
/// <remarks>
/// <para>
/// Umbraco finds this converter by type scanning. It has no <c>DefaultPropertyValueConverter</c> attribute, so it takes
/// over from Umbraco's <see cref="RteBlockRenderingValueConverter"/> (which has one), and hands everything to that
/// converter (resolved from the container, where its collection registers it), only adding the links to the HTML it returns.
/// </para>
/// <para>
/// The links are worked out every time the value is read: Umbraco's converter already uses
/// <see cref="PropertyCacheLevel.None"/> to render rich text per request, so a profile that's been hidden stops being
/// linked straight away. Outside a request (no <see cref="HttpContext"/>) the marks become plain text. In a backoffice
/// block preview (BlockPreview's <c>IsBlockPreviewRequest</c>, as the block views use) marks that aren't linked are
/// marked for the editor instead, so they can see where they are.
/// </para>
/// <para>The Delivery API (switched off on this site) isn't covered: this converter doesn't implement its interface.</para>
/// </remarks>
public sealed class RichTextProfileLinkValueConverter(
    RteBlockRenderingValueConverter inner,
    IHttpContextAccessor httpContextAccessor) : IPropertyValueConverter
{
    public bool IsConverter(IPublishedPropertyType propertyType) => inner.IsConverter(propertyType);

    public bool? IsValue(object? value, PropertyValueLevel level) => inner.IsValue(value, level);

    public Type GetPropertyValueType(IPublishedPropertyType propertyType) => inner.GetPropertyValueType(propertyType);

    public PropertyCacheLevel GetPropertyCacheLevel(IPublishedPropertyType propertyType) => inner.GetPropertyCacheLevel(propertyType);

    public object? ConvertSourceToIntermediate(IPublishedElement owner, IPublishedPropertyType propertyType, object? source, bool preview) =>
        inner.ConvertSourceToIntermediate(owner, propertyType, source, preview);

    public object? ConvertIntermediateToObject(
        IPublishedElement owner,
        IPublishedPropertyType propertyType,
        PropertyCacheLevel referenceCacheLevel,
        object? inter,
        bool preview)
    {
        var value = inner.ConvertIntermediateToObject(owner, propertyType, referenceCacheLevel, inter, preview);
        if (value is not IHtmlEncodedString html)
        {
            return value;
        }

        var markup = html.ToHtmlString() ?? string.Empty;
        if (!markup.Contains(RichTextProfileLinks.Attribute, StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        var httpContext = httpContextAccessor.HttpContext;
        var resolver = httpContext?.RequestServices.GetService<RichTextProfileLinkResolver>();
        return new HtmlEncodedString(RichTextProfileLinks.Render(
            markup,
            keys => resolver?.Resolve(keys) ?? new Dictionary<Guid, RichTextProfileLinkTarget>(),
            markMissing: httpContext?.Request.IsBlockPreviewRequest() == true));
    }
}

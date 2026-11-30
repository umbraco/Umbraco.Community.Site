using System.Globalization;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Extensions;

namespace UmbracoCommunity.Web.Features.Members.SignUp;

/// <summary>Which version of the tenant's privacy policy a visitor is agreeing to.</summary>
public interface IPrivacyPolicyVersionProvider
{
    /// <summary>
    /// The version of the privacy policy of the tenant <paramref name="content"/> belongs to: the privacy policy page's
    /// last update (ISO 8601, UTC), or null when the tenant has no privacy policy page yet.
    /// </summary>
    string? GetVersion(IPublishedContent content);
}

/// <summary>The privacy policy is the <c>privacy-policy</c> page directly under the tenant's root.</summary>
public sealed class PrivacyPolicyVersionProvider : IPrivacyPolicyVersionProvider
{
    public const string UrlSegment = "privacy-policy";

    public string? GetVersion(IPublishedContent content)
    {
        var page = content.Root()?.Children()?.FirstOrDefault(c =>
            string.Equals(c.UrlSegment(), UrlSegment, StringComparison.OrdinalIgnoreCase));
        return page == null ? null : FormatVersion(page.UpdateDate);
    }

    /// <summary>A page's update date as an ISO 8601 UTC timestamp, to the second.</summary>
    internal static string FormatVersion(DateTime updateDate) =>
        (updateDate.Kind == DateTimeKind.Utc ? updateDate : updateDate.ToUniversalTime())
            .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

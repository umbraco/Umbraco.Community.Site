namespace UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;

/// <summary>
/// Finds the member's public profile page on the site the request is for, which an assertion links to as its
/// <c>evidence</c> (the badge itself is issued to their hashed email, see <see cref="OpenBadgeRecipient"/>).
/// </summary>
public interface IOpenBadgeRecipientResolver
{
    /// <summary>
    /// The absolute profile URL of <paramref name="handle"/> under <paramref name="baseUri"/>, or null when the site has
    /// no community profile page (then the assertion has no evidence link).
    /// </summary>
    string? GetProfileUrl(Uri baseUri, string handle);
}

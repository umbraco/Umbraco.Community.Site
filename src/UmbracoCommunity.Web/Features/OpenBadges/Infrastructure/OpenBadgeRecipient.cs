using System.Security.Cryptography;
using System.Text;

namespace UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;

/// <summary>
/// The recipient of an assertion: a hashed email address, which is how Sessionize connects a badge to a speaker.
/// <see cref="Identity"/> is <c>sha256$</c> followed by the hex SHA-256 of the address in lowercase with
/// <see cref="Salt"/> added straight after it, as Open Badges 2.0 describes for hashed identities.
/// </summary>
public sealed record OpenBadgeRecipient(string Identity, string Salt)
{
    public const string HashPrefix = "sha256$";

    /// <summary>The SHA-256 of <paramref name="email"/> (trimmed, in lowercase) followed by <paramref name="salt"/>.</summary>
    public static byte[] HashEmail(string email, string salt) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(email.Trim().ToLowerInvariant() + salt));

    /// <summary>The recipient for an email hash made by <see cref="HashEmail"/> with the same <paramref name="salt"/>.</summary>
    public static OpenBadgeRecipient FromEmailHash(ReadOnlySpan<byte> emailHash, string salt) =>
        new(HashPrefix + Convert.ToHexStringLower(emailHash), salt);

    public static OpenBadgeRecipient ForEmail(string email, string salt) => FromEmailHash(HashEmail(email, salt), salt);
}

using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;

namespace UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;

/// <summary>
/// Makes and reads the id of a hosted MVP badge assertion. The id is
/// <c>base64url(utf8("{handle}:{year}") + emailHash + mac)</c>, where <c>emailHash</c> is the 32-byte salted SHA-256 of
/// the recipient's email (see <see cref="OpenBadgeRecipient.HashEmail"/>, with the salt from <see cref="Salt"/>) and
/// <c>mac</c> is the first 16 bytes of an HMAC-SHA256 over everything before it with
/// <see cref="OpenBadgesOptions.SigningKey"/>. It is stable (the same member, year and email always give the same id),
/// resolves back to handle, year and recipient without a database, and can't be made up without the key. Only the
/// hash is in the id, never the address itself.
/// </summary>
public sealed class MvpBadgeTokenService
{
    public const int EmailHashLength = 32;

    private const int MacLength = 16;
    private const int SaltLength = 8;
    private const int MaxHandleLength = 39; // GitHub's own limit.
    private const int MaxTokenLength = 128; // A 39-character handle gives 123.
    private const string MacContext = "umbraco-mvp-badge:v2:";
    private const string SaltContext = "umbraco-mvp-badge:salt:v1:";

    private readonly byte[]? _key;

    public MvpBadgeTokenService(IOptions<OpenBadgesOptions> options, ILogger<MvpBadgeTokenService> logger)
    {
        var key = options.Value.SigningKey;
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (key.Length < OpenBadgesOptions.MinSigningKeyLength)
        {
            // Never log the key itself.
            logger.LogError(
                "OpenBadges:SigningKey is shorter than {MinLength} characters; MVP badges are disabled",
                OpenBadgesOptions.MinSigningKeyLength);
            return;
        }

        _key = Encoding.UTF8.GetBytes(key);
    }

    /// <summary>False when no usable signing key is configured: then no badge can be issued or resolved.</summary>
    public bool IsConfigured => _key is not null;

    /// <summary>
    /// The salt for the email hash of <paramref name="handle"/>'s <paramref name="year"/> badge: derived from the key, so
    /// it differs per member and year, can't be guessed ahead, and the hosted assertion can be rebuilt without storing it.
    /// </summary>
    public string Salt(string handle, int year)
    {
        var key = _key ?? throw new InvalidOperationException("No OpenBadges:SigningKey configured.");
        byte[] message = [.. Encoding.UTF8.GetBytes(SaltContext), .. Payload(handle, year)];
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, message).AsSpan(0, SaltLength));
    }

    /// <param name="emailHash">The recipient's email hashed with <see cref="Salt"/>, by <see cref="OpenBadgeRecipient.HashEmail"/>.</param>
    public string Create(string handle, int year, ReadOnlySpan<byte> emailHash)
    {
        var key = _key ?? throw new InvalidOperationException("No OpenBadges:SigningKey configured.");
        if (emailHash.Length != EmailHashLength)
        {
            throw new ArgumentException($"An email hash is {EmailHashLength} bytes.", nameof(emailHash));
        }

        byte[] signed = [.. Payload(handle, year), .. emailHash];
        return Base64Url.EncodeToString([.. signed, .. Mac(key, signed)]);
    }

    /// <summary>Reads an id made by <see cref="Create"/>. False for anything malformed or signed with another key.</summary>
    public bool TryRead(string? token, out string handle, out int year, out byte[] emailHash)
    {
        handle = string.Empty;
        year = 0;
        emailHash = [];

        if (_key is null || string.IsNullOrEmpty(token) || token.Length > MaxTokenLength || !Base64Url.IsValid(token))
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(token);
        }
        catch (FormatException)
        {
            return false;
        }

        // Only the canonical spelling: base64 can carry unused bits in its last character, and two ids for one
        // assertion would make the hosted id differ from the one baked into the image.
        if (bytes.Length <= EmailHashLength + MacLength || Base64Url.EncodeToString(bytes) != token)
        {
            return false;
        }

        var signed = bytes.AsSpan(0, bytes.Length - MacLength);
        var mac = bytes.AsSpan(bytes.Length - MacLength);
        if (!CryptographicOperations.FixedTimeEquals(mac, Mac(_key, signed)))
        {
            return false;
        }

        var text = Encoding.UTF8.GetString(signed[..^EmailHashLength]);
        var separator = text.LastIndexOf(':');
        if (separator <= 0
            || separator > MaxHandleLength
            || !int.TryParse(text.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out year))
        {
            year = 0;
            return false;
        }

        handle = text[..separator];
        emailHash = signed[^EmailHashLength..].ToArray();
        return true;
    }

    private static byte[] Payload(string handle, int year) =>
        Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{handle}:{year}"));

    private static byte[] Mac(byte[] key, ReadOnlySpan<byte> signed)
    {
        byte[] message = [.. Encoding.UTF8.GetBytes(MacContext), .. signed];
        return HMACSHA256.HashData(key, message)[..MacLength];
    }
}

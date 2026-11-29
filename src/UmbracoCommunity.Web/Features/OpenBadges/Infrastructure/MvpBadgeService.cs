using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using UmbracoCommunity.Web.Features.OpenBadges.Configuration;

namespace UmbracoCommunity.Web.Features.OpenBadges.Infrastructure;

/// <summary>
/// Issues the Open Badges 2.0 "Umbraco MVP" badges: one BadgeClass per MVP year that has artwork, and per member a
/// hosted Assertion, issued to their hashed email address and linking their profile page as evidence, whose id (see <see cref="MvpBadgeTokenService"/>) resolves
/// back to their handle, year and email hash. A member with an email address can download a baked badge for every year
/// they were an MVP that has artwork, past years included (those have expired). The one exception to the MVP rule is
/// <see cref="OpenBadgesOptions.AlwaysEligibleEmails"/>: those addresses always get the current MVP year's badge too.
/// Everything returns null when the feature is off (no signing key) or the badge isn't issuable.
/// </summary>
public sealed class MvpBadgeService(
    MvpBadgeTokenService tokens,
    MvpBadgeArtwork artwork,
    IMvpBadgeEligibility eligibility,
    IOpenBadgeRecipientResolver profiles,
    TimeProvider timeProvider,
    IOptions<OpenBadgesOptions> options)
{
    private readonly OpenBadgesOptions _options = options.Value;

    public bool IsEnabled => tokens.IsConfigured;

    /// <summary>
    /// Whether <paramref name="year"/>'s badge is issued: it has designed artwork, or it lies between
    /// <see cref="OpenBadgesOptions.FirstMvpYear"/> and the current MVP year (its artwork is then composed).
    /// </summary>
    public bool IsIssuable(int year) =>
        IsEnabled && (artwork.HasDesign(year) || (year >= _options.FirstMvpYear && year <= GetCurrentMvpYear()));

    /// <summary>
    /// The current MVP year: the newest year in the MVP list, or the MVP year the calendar is in (they run June to June)
    /// when that is newer, so a new year's badge is there from 1 June even before the list has it.
    /// </summary>
    public int GetCurrentMvpYear()
    {
        var now = timeProvider.GetUtcNow();
        var calendarYear = now.Month >= 6 ? now.Year : now.Year - 1;
        return Math.Max(eligibility.GetCurrentMvpYear() ?? calendarYear, calendarYear);
    }

    public JsonObject? GetIssuer(Uri baseUri) => IsEnabled ? OpenBadgeDocuments.Issuer(baseUri, _options) : null;

    public JsonObject? GetBadgeClass(Uri baseUri, int year) =>
        IsIssuable(year) ? OpenBadgeDocuments.MvpBadgeClass(baseUri, year, _options) : null;

    public byte[]? GetImage(int year) => IsIssuable(year) ? artwork.GetPng(year) : null;

    /// <summary>
    /// The years whose badge <paramref name="handle"/> can download, newest first: every year they were an MVP that has
    /// artwork, plus the current MVP year for an <see cref="OpenBadgesOptions.AlwaysEligibleEmails"/> address. Empty
    /// without an <paramref name="email"/>, since the badge is issued to it.
    /// </summary>
    public async Task<IReadOnlyList<int>> GetDownloadableYearsAsync(string? handle, string? email, CancellationToken cancellationToken = default)
    {
        if (!IsEnabled || string.IsNullOrWhiteSpace(handle) || string.IsNullOrWhiteSpace(email))
        {
            return [];
        }

        IEnumerable<int> years = (await eligibility.GetStatusAsync(handle, cancellationToken)).Years;
        if (IsAlwaysEligible(email))
        {
            years = years.Append(GetCurrentMvpYear());
        }

        return years.Where(IsIssuable).Distinct().OrderByDescending(y => y).ToList();
    }

    /// <summary>
    /// The hosted assertion for <paramref name="id"/>, or null when the id is not one we made, or its handle was not an
    /// MVP in its year. A past year resolves (with <c>expires</c> in the past) so verifiers show it as expired.
    /// The recipient comes from the id, so the assertion never changes, even if the member later changes their email.
    /// </summary>
    public async Task<JsonObject?> GetAssertionAsync(Uri baseUri, string id, CancellationToken cancellationToken = default)
    {
        if (!tokens.TryRead(id, out var handle, out var year, out var emailHash) || !IsIssuable(year))
        {
            return null;
        }

        var salt = tokens.Salt(handle, year);
        if (!IsAlwaysEligible(emailHash, salt) && !(await eligibility.GetStatusAsync(handle, cancellationToken)).Years.Contains(year))
        {
            return null;
        }

        var recipient = OpenBadgeRecipient.FromEmailHash(emailHash, salt);
        return OpenBadgeDocuments.MvpAssertion(baseUri, id, year, recipient, profiles.GetProfileUrl(baseUri, handle), _options);
    }

    /// <summary>
    /// The <paramref name="year"/> badge image of <paramref name="handle"/>, issued to <paramref name="email"/>, with
    /// their assertion baked in, or null unless they can download that year (see <see cref="GetDownloadableYearsAsync"/>).
    /// </summary>
    public async Task<byte[]?> BakeAsync(Uri baseUri, string? handle, string? email, int year, CancellationToken cancellationToken = default)
    {
        if (handle is null || email is null || !(await GetDownloadableYearsAsync(handle, email, cancellationToken)).Contains(year))
        {
            return null;
        }

        var image = artwork.GetPng(year);
        if (image is null)
        {
            return null;
        }

        var salt = tokens.Salt(handle, year);
        var emailHash = OpenBadgeRecipient.HashEmail(email, salt);
        var recipient = OpenBadgeRecipient.FromEmailHash(emailHash, salt);

        // Open Badges 2.0 baking stores the assertion JSON itself; its id is the hosted URL a verifier re-fetches.
        var assertion = OpenBadgeDocuments.MvpAssertion(baseUri, tokens.Create(handle, year, emailHash), year, recipient, profiles.GetProfileUrl(baseUri, handle), _options);
        var baked = _options.BakeAssertionUrl ? assertion["id"]!.GetValue<string>() : assertion.ToJsonString();
        return PngBadgeBaker.Bake(image, baked);
    }

    private bool IsAlwaysEligible(string email) =>
        _options.AlwaysEligibleEmails.Any(e => string.Equals(e.Trim(), email.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="emailHash"/> is one of the always-eligible addresses, hashed with <paramref name="salt"/>.</summary>
    private bool IsAlwaysEligible(byte[] emailHash, string salt) =>
        _options.AlwaysEligibleEmails.Any(e =>
            !string.IsNullOrWhiteSpace(e)
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(OpenBadgeRecipient.HashEmail(e, salt), emailHash));
}

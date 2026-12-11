using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Cache;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Reads which package and version a release address (e.g. <c>https://www.nuget.org/packages/Cultiv.Hangfire/5.5.2</c>)
/// is for. Anything that isn't a NuGet package address has no package id or version here.
/// </summary>
public static partial class PackageReleases
{
    /// <summary>The package id (lower-cased) of a NuGet package address, or null.</summary>
    public static string? IdOf(string? url) => Segments(url) is { } s ? s.Id : null;

    /// <summary>The version of a NuGet package address that names one, or null.</summary>
    public static string? VersionOf(string? url) => Segments(url) is { Version: { } v } ? v : null;

    /// <summary>True when two versions are the same, ignoring case and build metadata (<c>+...</c>).</summary>
    public static bool SameVersion(string? a, string? b) =>
        a != null && b != null
        && string.Equals(a.Split('+')[0], b.Split('+')[0], StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True when <paramref name="version"/> is a major release of a package whose versions are <paramref name="versions"/>:
    /// a stable version whose major number is higher than that of every stable version below it (4.2.1 to 5.0.0, or 0.9.0
    /// to 1.0.0). Pre-releases are never major releases and are ignored as earlier versions, so 6.0.0-beta isn't one and
    /// 6.0.0 after it still is. The first stable version (nothing stable below it) isn't one either, and neither is a version
    /// that can't be read. Versions are compared by number, not by release date, so a fix to an older line released after
    /// a newer major (2.1.1 after 3.0.0) is routine.
    /// </summary>
    public static bool IsMajorRelease(string? version, IEnumerable<string> versions)
    {
        if (!SemanticVersion.TryParse(version, out var release) || release.IsPreRelease)
        {
            return false;
        }

        var earlierStable = versions
            .Select(v => SemanticVersion.TryParse(v, out var parsed) ? parsed : null)
            .Where(v => v is { IsPreRelease: false } && v.CompareNumbers(release) < 0)
            .ToList();
        return earlierStable.Count > 0 && earlierStable.All(v => v!.Major < release.Major);
    }

    /// <summary>
    /// True for a package's page on the Umbraco Marketplace (e.g. <c>https://marketplace.umbraco.com/package/umbraco.community.goatcounter</c>),
    /// which is what a "Listed … on Umbraco Marketplace" activity links to. A package is listed only once, so such an
    /// item is always a highlight (see <see cref="ProfileTimelineEntry.IsMarketplaceListing"/>).
    /// </summary>
    public static bool IsMarketplaceListing(string? url) =>
        url != null
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme is "https" or "http"
        && uri.Host.Equals("marketplace.umbraco.com", StringComparison.OrdinalIgnoreCase)
        && uri.Segments.Length >= 3
        && uri.Segments[1].Equals("package/", StringComparison.OrdinalIgnoreCase)
        && uri.Segments[2].Trim('/').Length > 0;

    /// <summary>NuGet package ids: letters, digits, dots, dashes and underscores. Checked before an id goes into an address.</summary>
    public static bool IsValidId(string id) => id.Length is > 0 and <= 128 && ValidId().IsMatch(id);

    private static (string Id, string? Version)? Segments(string? url)
    {
        if (url == null
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !uri.Host.EndsWith("nuget.org", StringComparison.OrdinalIgnoreCase)
            || uri.Segments.Length < 3
            || !uri.Segments[1].Equals("packages/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var id = uri.Segments[2].TrimEnd('/');
        var version = uri.Segments.Length > 3 ? uri.Segments[3].TrimEnd('/') : null;
        return IsValidId(id) ? (id.ToLowerInvariant(), version) : null;
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex ValidId();

    /// <summary>
    /// The parts of a NuGet version that matter here: up to four numbers (<c>1.2.3</c>, or <c>1.2.3.4</c> for older
    /// packages) and whether it has a pre-release label (<c>-beta.1</c>). Build metadata (<c>+...</c>) is ignored.
    /// </summary>
    private sealed record SemanticVersion(int[] Numbers, bool IsPreRelease)
    {
        public int Major => Numbers[0];

        public static bool TryParse(string? value, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SemanticVersion? version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var withoutMetadata = value.Trim().Split('+')[0];
            var dash = withoutMetadata.IndexOf('-');
            var core = dash >= 0 ? withoutMetadata[..dash] : withoutMetadata;
            var parts = core.Split('.');
            if (parts.Length is < 1 or > 4 || (dash >= 0 && dash == withoutMetadata.Length - 1))
            {
                return false;
            }

            var numbers = new int[4];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                {
                    return false;
                }
            }

            version = new SemanticVersion(numbers, dash >= 0);
            return true;
        }

        /// <summary>Compares the numbers only (1.2 and 1.2.0 are equal), not the pre-release label.</summary>
        public int CompareNumbers(SemanticVersion other)
        {
            for (var i = 0; i < Numbers.Length; i++)
            {
                var compared = Numbers[i].CompareTo(other.Numbers[i]);
                if (compared != 0)
                {
                    return compared;
                }
            }

            return 0;
        }
    }
}

/// <summary>
/// Finds every version a package was released with, so a release can be told apart as the package's first, a major one
/// (see <see cref="PackageReleases.IsMajorRelease"/>) or a routine one. The content platform only sends the version of
/// each release, not the one before it, so this is where the earlier versions come from.
/// </summary>
public interface IPackageVersionLookup
{
    /// <summary>The package's versions, oldest first, or null when they aren't known (not found, or NuGet could not be reached).</summary>
    Task<IReadOnlyList<string>?> GetVersionsAsync(string packageId, CancellationToken cancellationToken = default);
}

/// <summary>
/// <see cref="IPackageVersionLookup"/> backed by NuGet's package index (<c>v3-flatcontainer</c>), which lists a
/// package's versions oldest first. Only the package id goes out. The list is kept for a week: a release newer than the
/// kept list is still judged right, as only the versions below it matter, and those were out before it. "Not known" is
/// kept only briefly, so a hiccup at NuGet doesn't hide a new package or a major release for long.
/// </summary>
public sealed class NuGetVersionLookup : IPackageVersionLookup
{
    private const string CacheKeyPrefix = "NuGetVersions:";
    private static readonly TimeSpan KnownFor = TimeSpan.FromDays(7);
    private static readonly TimeSpan UnknownFor = TimeSpan.FromMinutes(15);

    private readonly HttpClient _http;
    private readonly AppCaches _appCaches;
    private readonly ILogger<NuGetVersionLookup> _logger;

    public NuGetVersionLookup(HttpClient http, AppCaches appCaches, ILogger<NuGetVersionLookup> logger)
    {
        _http = http;
        _appCaches = appCaches;
        _logger = logger;
    }

    public async Task<IReadOnlyList<string>?> GetVersionsAsync(string packageId, CancellationToken cancellationToken = default)
    {
        var id = packageId.ToLowerInvariant();
        if (!PackageReleases.IsValidId(id))
        {
            return null;
        }

        var key = CacheKeyPrefix + id;
        if (_appCaches.RuntimeCache.Get(key) is Known cached)
        {
            return cached.Versions;
        }

        IReadOnlyList<string>? versions = null;
        try
        {
            var index = await _http.GetFromJsonAsync<VersionIndex>($"v3-flatcontainer/{id}/index.json", cancellationToken);
            versions = index?.Versions is { Count: > 0 } listed ? listed : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Could not read the version list of package {PackageId} from NuGet.", id);
        }

        _appCaches.RuntimeCache.Insert(key, () => new Known(versions), versions != null ? KnownFor : UnknownFor);
        return versions;
    }

    private sealed record Known(IReadOnlyList<string>? Versions);

    private sealed record VersionIndex(IReadOnlyList<string>? Versions);
}

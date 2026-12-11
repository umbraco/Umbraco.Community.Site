using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace UmbracoCommunity.Web.Features.Profiles.Slugs;

/// <summary>
/// The rules for a profile address (the last part of <c>/profile/{slug}</c>). They are GitHub's username rules, so
/// every GitHub handle is a valid slug and the content finder needs one pattern for both.
/// </summary>
public static partial class ProfileSlug
{
    /// <summary>The longest slug a member can choose (GitHub's own limit for a username).</summary>
    public const int MaxLength = 39;

    /// <summary>The column size, matching <c>GitHubHandle</c>'s, so any stored handle fits.</summary>
    public const int ColumnLength = 100;

    // Letters, digits and single hyphens, no leading, trailing or doubled hyphen, at most 39 characters.
    [GeneratedRegex(@"^[a-zA-Z\d](?:[a-zA-Z\d]|-(?=[a-zA-Z\d])){0,38}$")]
    private static partial Regex Pattern();

    /// <summary>True when <paramref name="value"/> could be a profile address.</summary>
    public static bool IsValid([NotNullWhen(true)] string? value) => value != null && Pattern().IsMatch(value);

    /// <summary>
    /// A slug as a member typed it, trimmed and lower-cased, or null when it isn't a valid slug. Chosen slugs are stored
    /// lower-case; a slug that starts as the GitHub handle keeps the handle's own case.
    /// </summary>
    public static string? Normalize(string? value)
    {
        var trimmed = value?.Trim().ToLowerInvariant();
        return IsValid(trimmed) ? trimmed : null;
    }

    /// <summary>True when two slugs are the same address (case doesn't matter).</summary>
    public static bool AreSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Stand-in addresses for a member whose handle is already taken: <c>{handle}-2</c>, <c>{handle}-3</c>, …, with the
    /// handle shortened when needed so each stays within <see cref="MaxLength"/>.
    /// </summary>
    public static IEnumerable<string> Alternatives(string handle)
    {
        for (var n = 2; ; n++)
        {
            var suffix = "-" + n;
            var stem = handle.Length + suffix.Length > MaxLength ? handle[..(MaxLength - suffix.Length)].TrimEnd('-') : handle;
            yield return stem + suffix;
        }
    }
}

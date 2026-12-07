using System.Text.Json.Serialization;

namespace UmbracoCommunity.Web.Features.Feeds.CommunityBlogs;

/// <summary>One author of a community blog post. A post can have several, in the order the content platform gives them.</summary>
public sealed record CommunityBlogAuthor(string Name, string? AvatarUrl, string? ProfileUrl)
{
    /// <summary>
    /// A card shows at most this many avatars; more authors get a "+N" bubble after them (the
    /// names are all listed in the text).
    /// </summary>
    public const int MaxAvatars = 3;

    /// <summary>
    /// Up to two letters standing in for a missing avatar: the first letters of the first and last
    /// words ("Bernadet Goey" → "BG", "Dutch Umbraco Alliance" → "DA", "Kim" → "K").
    /// </summary>
    [JsonIgnore]
    public string Initials
    {
        get
        {
            var words = Name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(w => char.IsLetterOrDigit(w[0]))
                .ToArray();
            if (words.Length == 0)
            {
                return Name.Trim().Length > 0 ? Name.Trim()[..1].ToUpperInvariant() : string.Empty;
            }

            var first = char.ToUpperInvariant(words[0][0]);
            return words.Length == 1 ? first.ToString() : $"{first}{char.ToUpperInvariant(words[^1][0])}";
        }
    }

    /// <summary>
    /// The text that goes before the author at <paramref name="index"/> when <paramref name="count"/>
    /// names are listed: nothing before the first, " &amp; " before the last, ", " otherwise. So the
    /// names read "A", "A &amp; B", "A, B &amp; C".
    /// </summary>
    public static string Separator(int index, int count)
        => index <= 0 ? string.Empty : index == count - 1 ? " & " : ", ";

    /// <summary>The authors' names as one line ("A", "A &amp; B", "A, B &amp; C"), or null when there are none.</summary>
    public static string? JoinNames(IReadOnlyList<CommunityBlogAuthor> authors)
    {
        if (authors.Count == 0)
        {
            return null;
        }

        return string.Concat(authors.Select((author, index) => Separator(index, authors.Count) + author.Name));
    }

    /// <summary>
    /// Leaves out authors without a name and repeats of the same author (same name, ignoring case,
    /// and same profile URL), keeping the order and the first of each.
    /// </summary>
    public static IReadOnlyList<CommunityBlogAuthor> Distinct(IEnumerable<CommunityBlogAuthor?> authors)
    {
        var seen = new HashSet<(string, string?)>();
        var result = new List<CommunityBlogAuthor>();
        foreach (var author in authors)
        {
            if (author is null || string.IsNullOrWhiteSpace(author.Name))
            {
                continue;
            }

            if (seen.Add((author.Name.Trim().ToUpperInvariant(), author.ProfileUrl)))
            {
                result.Add(author);
            }
        }

        return result;
    }
}

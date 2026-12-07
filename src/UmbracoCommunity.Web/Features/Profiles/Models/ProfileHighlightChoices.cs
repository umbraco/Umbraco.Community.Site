namespace UmbracoCommunity.Web.Features.Profiles.Models;

/// <summary>What a member has chosen their timeline's highlights are made of (see <see cref="ProfileHighlights"/>).</summary>
/// <param name="Sections">The ticked keys (see <see cref="ProfileHighlights.SectionKeys"/>). Null = the default highlights; empty = no section.</param>
/// <param name="ActivityIds">The ids of single activities added to the highlights.</param>
public sealed record ProfileHighlightChoices(IReadOnlyList<string>? Sections, IReadOnlyList<string> ActivityIds)
{
    /// <summary>The default highlights, with no single items added.</summary>
    public static readonly ProfileHighlightChoices Default = new(null, []);
}

namespace UmbracoCommunity.Web.Features.Profiles.Slugs;

/// <summary>Whose profile an address leads to.</summary>
/// <param name="Handle">The member's GitHub handle, the key every other profile lookup uses.</param>
/// <param name="Slug">The profile's current address.</param>
/// <param name="IsCurrent">False when the address is the member's handle and their profile has another address, so the page redirects to <paramref name="Slug"/>.</param>
/// <param name="IsVisible">True when the profile is finished and shown to everyone.</param>
public sealed record ProfileSlugMatch(string Handle, string Slug, bool IsCurrent, bool IsVisible = true);

/// <summary>What happened when a member asked for a new profile address.</summary>
public enum ProfileSlugChange
{
    /// <summary>The member has no profile yet.</summary>
    NoProfile,

    /// <summary>It already was their address.</summary>
    Unchanged,

    /// <summary>Another member uses it.</summary>
    Taken,

    /// <summary>The profile has the new address.</summary>
    Changed,
}

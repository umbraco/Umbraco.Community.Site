using UmbracoCommunity.Web.Features.Profiles.Models;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Supplies a <see cref="CommunityProfile"/> for a member's GitHub handle (not the profile's
/// address, which <see cref="UmbracoCommunity.Web.Routing.CommunityProfileContentFinder"/> resolves to the handle first). Phase 1 is backed by an in-repo fixture (<see cref="DummyProfileDataProvider"/>);
/// a later phase swaps in an external-platform-backed implementation with no change to callers.
/// </summary>
public interface IProfileDataProvider
{
    /// <summary>
    /// Returns the profile for the given <paramref name="handle"/>, or <c>null</c> if no
    /// such profile exists (the caller renders a 404).
    /// </summary>
    /// <param name="handle">The member's GitHub handle.</param>
    /// <param name="includeHidden">
    /// Also return a profile its owner has not shown yet. Only pass <c>true</c> when the
    /// signed-in member is the owner of <paramref name="handle"/>.
    /// </param>
    Task<CommunityProfile?> GetProfileAsync(string handle, bool includeHidden = false, CancellationToken cancellationToken = default);
}

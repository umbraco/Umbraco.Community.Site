using Examine;
using Microsoft.Extensions.Logging;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Profiles.Search;

/// <summary>
/// Keeps <see cref="CommunityProfilesIndex"/> current. Examine indexes are local to each server, so a change updates the
/// index of the server it happened on (<see cref="RefreshAsync"/>, <see cref="Remove"/>), and
/// <see cref="CommunityProfilesIndexJob"/> rebuilds it on every server at start-up and every few minutes, so the
/// others catch up. Failures are logged, never thrown: search just misses a profile until the next rebuild.
/// </summary>
public sealed class CommunityProfilesIndexer(
    IExamineManager examineManager,
    MemberProfileStore store,
    ILogger<CommunityProfilesIndexer> logger)
{
    /// <summary>Replaces the whole index with the profiles that belong in it now.</summary>
    public async Task RebuildAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetIndex(out var index))
        {
            return;
        }

        try
        {
            var profiles = await store.ListVisibleAsync(ct: cancellationToken);
            index.CreateIndex();
            index.IndexItems(CommunityProfilesIndex.BuildValueSets(profiles));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to rebuild the community profiles index.");
        }
    }

    /// <summary>
    /// Updates one member's entry after their name, visibility or directory choice changed: (re)adds it when the profile
    /// belongs in the index, removes it otherwise.
    /// </summary>
    public async Task RefreshAsync(Guid memberKey, CancellationToken cancellationToken = default)
    {
        if (!TryGetIndex(out var index))
        {
            return;
        }

        try
        {
            var profiles = await store.ListVisibleAsync(memberKeys: [memberKey], ct: cancellationToken);
            var valueSets = CommunityProfilesIndex.BuildValueSets(profiles).ToList();
            if (valueSets.Count > 0)
            {
                index.IndexItems(valueSets);
            }
            else
            {
                index.DeleteFromIndex(memberKey.ToString());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Failed to update member {MemberKey} in the community profiles index.", memberKey);
        }
    }

    /// <summary>Removes a member's entry, e.g. when their account is deleted.</summary>
    public void Remove(Guid memberKey)
    {
        if (!TryGetIndex(out var index))
        {
            return;
        }

        try
        {
            index.DeleteFromIndex(memberKey.ToString());
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to remove member {MemberKey} from the community profiles index.", memberKey);
        }
    }

    private bool TryGetIndex(out IIndex index)
    {
        if (examineManager.TryGetIndex(CommunityProfilesIndex.IndexName, out index!))
        {
            return true;
        }

        logger.LogWarning("Community profiles index '{Index}' not found; skipping indexing.", CommunityProfilesIndex.IndexName);
        return false;
    }
}

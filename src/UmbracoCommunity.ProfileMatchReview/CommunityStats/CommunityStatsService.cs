using Microsoft.Extensions.Options;
using UmbracoCommunity.ProfileMatchReview.Api.Models;
using UmbracoCommunity.Web.Features.Mvp.Infrastructure;
using UmbracoCommunity.Web.Features.SeasonCards;

namespace UmbracoCommunity.ProfileMatchReview.CommunityStats;

/// <summary>
/// Builds the Community stats dashboard's data: every member profile with its Wrapped cards for the latest season, its
/// place on the MVP list and whether it counts as HQ (the <see cref="CommunityStatsGroups.HqMemberGroupName"/> group, or
/// a teammate on the content platform via <see cref="TeammateStatusCache"/>).
/// </summary>
public sealed class CommunityStatsService
{
    private readonly CommunityStatsStore _store;
    private readonly IMvpDataService _mvpDataService;
    private readonly IHqMemberGroupReader _hqGroupReader;
    private readonly TeammateStatusCache _teammates;
    private readonly ICommunityProfilePageUrl _profilePageUrl;
    private readonly SeasonCardAccessService _seasonCardAccess;
    private readonly IOptionsMonitor<SeasonCardOptions> _seasonCardOptions;

    public CommunityStatsService(
        CommunityStatsStore store,
        IMvpDataService mvpDataService,
        IHqMemberGroupReader hqGroupReader,
        TeammateStatusCache teammates,
        ICommunityProfilePageUrl profilePageUrl,
        SeasonCardAccessService seasonCardAccess,
        IOptionsMonitor<SeasonCardOptions> seasonCardOptions)
    {
        _store = store;
        _mvpDataService = mvpDataService;
        _hqGroupReader = hqGroupReader;
        _teammates = teammates;
        _profilePageUrl = profilePageUrl;
        _seasonCardAccess = seasonCardAccess;
        _seasonCardOptions = seasonCardOptions;
    }

    public async Task<CommunityStatsResponse> GetAsync(CancellationToken ct = default)
    {
        // The season that has started most recently, so the counts stay on it after it ends.
        var seasonYear = SeasonCardSeason.LatestSeasonYear(_seasonCardAccess.Today(), _seasonCardOptions.CurrentValue);
        var rows = await _store.ListMembersAsync(seasonYear, ct);

        var mvpYears = _mvpDataService.GetAll();
        var inHqGroup = await _hqGroupReader.GetMembersInGroupAsync(rows.Select(r => r.MemberKey).ToList(), ct);
        var teammates = await _teammates.GetAsync(rows.Select(r => r.Handle), ct);

        var hqPending = 0;
        var hqFailed = 0;
        var members = new List<CommunityStatsMemberResponse>(rows.Count);
        foreach (var row in rows.OrderByDescending(r => r.CreatedUtc))
        {
            var teammate = teammates.GetValueOrDefault(row.Handle.Trim(), TeammateCheck.NotTeammate);
            var hq = CommunityStatsGroups.HqStatusOf(teammate, inHqGroup.Contains(row.MemberKey));
            if (hq == HqStatus.Unknown)
            {
                if (teammate == TeammateCheck.Failed) hqFailed++;
                else hqPending++;
            }

            members.Add(new CommunityStatsMemberResponse(
                row.Handle,
                row.Slug,
                row.Name,
                row.CreatedUtc,
                row.OnboardingCompletedUtc,
                row.IsProfileVisible,
                row.IsListedInDirectory,
                CommunityStatsGroups.MvpStatusOf(row.Handle, mvpYears),
                hq,
                row.WrappedCards,
                row.FirstWrappedCardUtc,
                row.Cards.Select(c => new CommunityStatsCardResponse(c.Number, c.AnimalName, c.AnimalKind, c.ShareId, c.CreatedUtc)).ToList()));
        }

        return new CommunityStatsResponse(
            seasonYear,
            _mvpDataService.GetLatest()?.Year,
            _profilePageUrl.Get(),
            _profilePageUrl.GetWrappedUrl(),
            hqPending,
            hqFailed,
            members);
    }
}

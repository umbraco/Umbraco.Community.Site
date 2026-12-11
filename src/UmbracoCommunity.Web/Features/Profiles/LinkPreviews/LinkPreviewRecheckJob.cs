using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Umbraco.Cms.Core.Sync;
using Umbraco.Cms.Infrastructure.BackgroundJobs;
using UmbracoCommunity.Web.Features.Profiles.Data;

namespace UmbracoCommunity.Web.Features.Profiles.LinkPreviews;

/// <summary>
/// Gives links that couldn't be loaded another try. A link's page is read once, when it is added or its address
/// changes; a site that was slow or briefly down at that moment would otherwise show "Couldn't be reached" for good.
/// Every <see cref="RunPeriod"/> this reads up to <see cref="BatchSize"/> such links that haven't been checked for
/// <see cref="RecheckAfter"/>, longest-unchecked first, one at a time. A link that is still unreachable just gets a
/// new check time, so it comes round again a day later. Only the scheduling publisher (or a single server) runs it.
/// </summary>
public sealed class LinkPreviewRecheckJob : RecurringBackgroundJobBase
{
    internal static readonly TimeSpan RunPeriod = TimeSpan.FromHours(1);
    internal static readonly TimeSpan RecheckAfter = TimeSpan.FromDays(1);
    internal const int BatchSize = 20;

    private static readonly ServerRole[] AllowedServerRoles = [ServerRole.Single, ServerRole.SchedulingPublisher];

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<LinkPreviewRecheckJob> _logger;

    public LinkPreviewRecheckJob(IServiceScopeFactory scopeFactory, TimeProvider timeProvider, ILogger<LinkPreviewRecheckJob> logger)
        : base(RunPeriod)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <summary>Well after start-up, so it never competes with a cold start.</summary>
    public override TimeSpan Delay => TimeSpan.FromMinutes(10);

    public override ServerRole[] ServerRoles => AllowedServerRoles;

    public override async Task RunJobAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<MemberProfileStore>();
            var previews = scope.ServiceProvider.GetRequiredService<LinkPreviewService>();

            var due = await store.GetUnreachableFeedsDueAsync(_timeProvider.GetUtcNow().UtcDateTime - RecheckAfter, BatchSize, cancellationToken);
            if (due.Count == 0)
            {
                return;
            }

            var reachable = 0;
            foreach (var feed in due)
            {
                var preview = await previews.FetchAsync(feed.Url, cancellationToken);
                if (await store.RefreshFeedPreviewAsync(feed.Id, feed.Url, preview, cancellationToken)
                    && preview.Status == LinkPreviewStatus.Available)
                {
                    reachable++;
                }
            }

            _logger.LogInformation("Re-checked {Count} unreachable links; {Reachable} can be reached now.", due.Count, reachable);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down; the next run picks up where this one stopped.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Re-checking unreachable links failed.");
        }
    }
}

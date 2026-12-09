using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UmbracoCommunity.Web.Features.Profiles;

/// <summary>
/// Fetches the older activity queued in <see cref="ProfileHistoryFillQueue"/>, at most
/// <see cref="ProfileHistory.MaxConcurrentFills"/> members at once (see <see cref="ProfileActivityService.FillHistoryAsync"/>).
/// Runs on every server: each keeps its own copy in its runtime cache.
/// </summary>
public sealed class ProfileHistoryFillService(
    ProfileHistoryFillQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<ProfileHistoryFillService> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, ProfileHistory.MaxConcurrentFills).Select(_ => WorkAsync(stoppingToken)));

    private async Task WorkAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            ProfileHistoryFillRequest request;
            try
            {
                request = await queue.ReadAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                using var scope = scopeFactory.CreateScope();
                var activity = scope.ServiceProvider.GetRequiredService<ProfileActivityService>();
                await activity.FillHistoryAsync(request.Handle, request.Groups, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Could not fetch a member's older activity");
            }
            finally
            {
                queue.Complete(request.Handle);
            }
        }
    }
}

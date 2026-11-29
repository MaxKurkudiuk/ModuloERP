using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.API.BackgroundServices;

/// <summary>
/// Safety-net sweeper for the stock-movement journal (Stage 22, Step 4).
/// A <see cref="PeriodicTimer"/> fires every <c>Analytics:MovementPollSeconds</c>
/// and each tick drains pending stock movements into the movements read model
/// via <see cref="IReadModelProjector.ProjectPendingMovementsAsync"/>. This
/// catches events that were missed — for example a job dropped because the
/// queue was full, or a handler that failed to enqueue. Each tick runs in its
/// own DI scope through the scoped projector. A failed sweep is logged and
/// retried on the next tick; the timer must never stop.
/// <para>
/// Disabled when <c>Analytics:MovementPollSeconds</c> is &lt;= 0 (the
/// integration-test configuration). It runs in both projection modes: in
/// Inline mode the events project directly, and this sweep only covers the
/// movements that were missed.
/// </para>
/// </summary>
public class StockMovementProjectionWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AnalyticsOptions> options,
    ILogger<StockMovementProjectionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollSeconds = options.Value.MovementPollSeconds;
        if (pollSeconds <= 0)
        {
            logger.LogInformation(
                "StockMovementProjectionWorker disabled (Analytics:MovementPollSeconds={Seconds}).",
                pollSeconds);
            return;
        }

        // pollSeconds is a positive int here (<= 0 already returned), so the
        // interval is at least one second — no hot-loop risk.
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(pollSeconds));

        logger.LogInformation(
            "StockMovementProjectionWorker started (safety-net sweep every {Seconds} seconds).",
            pollSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            bool fired;
            try
            {
                // This BCL's PeriodicTimer names the async wait
                // WaitForNextTickAsync (returning ValueTask&lt;bool&gt;) rather
                // than the standard WaitForNextTimerAsync.
                fired = await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                logger.LogInformation("StockMovementProjectionWorker stopping.");
                return;
            }

            if (!fired)
            {
                continue;
            }

            try
            {
                await ProjectPendingMovementsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                logger.LogInformation("StockMovementProjectionWorker stopping.");
                return;
            }
            catch (Exception ex)
            {
                // A failed sweep must never kill the worker; the next tick retries.
                logger.LogWarning(ex, "Movement safety-net sweep failed; will retry on the next poll.");
            }
        }

        logger.LogInformation("StockMovementProjectionWorker stopping.");
    }

    /// <summary>Drains pending movements in its own scope through the scoped projector.</summary>
    private async Task ProjectPendingMovementsAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
        await projector.ProjectPendingMovementsAsync();
    }
}

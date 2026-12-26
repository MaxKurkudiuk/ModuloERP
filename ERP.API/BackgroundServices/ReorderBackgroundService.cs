using ERP.Modules.Purchasing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.API.BackgroundServices;

/// <summary>
/// Periodic auto-reorder (Stage 20.5). Off unless
/// <c>Purchasing:AutoReorderEnabled</c> is true; the interval comes from
/// <c>Purchasing:ReorderIntervalHours</c> (default 24). Each run creates Draft
/// orders for triggered rules through <see cref="IReorderService"/>.
/// Registered unconditionally so the flag can be flipped without code changes;
/// the test host sets it to false.
/// </summary>
public class ReorderBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ReorderBackgroundService> logger) : BackgroundService
{
    // Give the host time to finish starting (migrations, DI warm-up) before the
    // first run touches the database.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("Purchasing:AutoReorderEnabled"))
        {
            logger.LogInformation(
                "Auto-reorder is disabled (Purchasing:AutoReorderEnabled=false).");
            return;
        }

        var hours = configuration.GetValue<double?>("Purchasing:ReorderIntervalHours") ?? 24;

        // Guard against 0/negative values turning this into a hot loop.
        var interval = TimeSpan.FromHours(Math.Max(hours, 1.0 / 60.0));

        if (!await DelayAsync(StartupDelay, stoppingToken))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);

            if (!await DelayAsync(interval, stoppingToken))
            {
                return;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var reorder = scope.ServiceProvider.GetRequiredService<IReorderService>();

            // Same routine as POST /api/v1/purchasing/reorder/generate.
            var result = await reorder.GenerateDraftsAsync("auto-reorder");

            logger.LogInformation(
                "Auto-reorder created {Orders} draft order(s), skipped {Skipped} item(s).",
                result.CreatedOrders.Count,
                result.SkippedItems.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-run: the transaction rolls back on dispose.
        }
        catch (Exception ex)
        {
            // A failed run must never kill the worker; the next tick retries.
            logger.LogError(ex, "Auto-reorder run failed.");
        }
    }

    private static async Task<bool> DelayAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(delay, stoppingToken);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}

using ERP.Modules.CRM.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ERP.API.BackgroundServices;

/// <summary>
/// Periodic RFM/tier refresh (Stage 21, Step 5). Recency ages even when no order
/// happens, so a customer silently drifts from Potential to AtRisk/Lost; this
/// worker recomputes every customer on a schedule.
/// <para>
/// Off unless <c>Crm:SegmentRefreshEnabled</c> is true; the interval comes from
/// <c>Crm:SegmentRefreshHours</c> (default 24). Registered unconditionally so the
/// flag can be flipped without code changes; the test host sets it to false.
/// </para>
/// </summary>
public class CrmMetricsBackgroundService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<CrmMetricsBackgroundService> logger) : BackgroundService
{
    // Give the host time to finish starting (migrations, DI warm-up) before the
    // first run touches the database.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue<bool>("Crm:SegmentRefreshEnabled"))
        {
            logger.LogInformation(
                "CRM segment refresh is disabled (Crm:SegmentRefreshEnabled=false).");
            return;
        }

        var hours = configuration.GetValue<double?>("Crm:SegmentRefreshHours") ?? 24;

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
            var metrics = scope.ServiceProvider.GetRequiredService<ICustomerMetricsService>();

            var updated = await metrics.RecalculateAllAsync(stoppingToken);

            logger.LogInformation("CRM segment refresh recalculated {Customers} customer(s).", updated);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down mid-run; the next host start recomputes.
        }
        catch (Exception ex)
        {
            // A failed run must never kill the worker; the next tick retries.
            logger.LogError(ex, "CRM segment refresh run failed.");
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

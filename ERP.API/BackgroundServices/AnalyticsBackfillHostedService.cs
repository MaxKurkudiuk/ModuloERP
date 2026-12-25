using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.API.BackgroundServices;

/// <summary>
/// One-shot startup backfill (Stage 22, Step 6). When
/// <c>Analytics:AutoBackfill</c> is true and any projection is still
/// uninitialized (fresh migration, lost checkpoint), it runs a full rebuild so
/// the read endpoints do not serve empty data. Large databases keep the flag
/// false and trigger <c>POST /api/v1/analytics/read-models/rebuild</c> manually.
/// <para>
/// Registered unconditionally so the flag can be flipped without code changes;
/// the integration-test host sets it to false. A failure is logged and never
/// stops the host - the status endpoint and the manual rebuild remain.
/// </para>
/// </summary>
public class AnalyticsBackfillHostedService(
    IServiceScopeFactory scopeFactory,
    IOptions<AnalyticsOptions> options,
    ILogger<AnalyticsBackfillHostedService> logger) : BackgroundService
{
    // Give the host time to finish starting (migrations, DI warm-up) before the
    // first run touches the database.
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(20);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.AutoBackfill)
        {
            logger.LogInformation(
                "AnalyticsBackfillHostedService disabled (Analytics:AutoBackfill=false).");
            return;
        }

        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

            var uninitialized = await db.ProjectionCheckpoints
                .AsNoTracking()
                .Where(c => !c.IsInitialized)
                .Select(c => c.Name)
                .ToListAsync(stoppingToken);

            if (uninitialized.Count == 0)
            {
                logger.LogInformation("Analytics auto-backfill skipped: every projection is initialized.");
                return;
            }

            logger.LogInformation(
                "Analytics auto-backfill starting for uninitialized projection(s): {Projections}.",
                string.Join(", ", uninitialized));

            var rebuild = scope.ServiceProvider.GetRequiredService<IReadModelRebuildService>();
            var result = await rebuild.RebuildAllAsync(stoppingToken);

            logger.LogInformation(
                "Analytics auto-backfill finished: {Projections} projection(s) rebuilt.",
                result.Projections.Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        catch (Exception ex)
        {
            logger.LogError(ex,
                "Analytics auto-backfill failed; the read models stay uninitialized until a manual rebuild.");
        }
    }
}

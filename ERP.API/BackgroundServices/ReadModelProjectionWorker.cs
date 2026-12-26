using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.API.BackgroundServices;

/// <summary>
/// Background consumer of the read-model projection queue (Stage 22, Step 4).
/// Reads jobs from <see cref="IReadModelQueue"/> one by one; every job runs in
/// its own DI scope through the scoped <see cref="IReadModelProjector"/>. A job
/// is retried up to 3 times with a small backoff; when it still fails the
/// worker logs it, records the error in the projection's
/// <see cref="ProjectionCheckpoint.LastError"/> and keeps running — one bad job
/// must never stop the pipeline.
/// <para>
/// With <c>Analytics:ProjectionMode=Inline</c> the worker does nothing: events
/// project directly on the request path (the integration-test configuration).
/// Registered unconditionally so the mode can be switched without code changes.
/// </para>
/// </summary>
public class ReadModelProjectionWorker(
    IReadModelQueue queue,
    IServiceScopeFactory scopeFactory,
    IOptions<AnalyticsOptions> options,
    ILogger<ReadModelProjectionWorker> logger) : BackgroundService
{
    private const int MaxAttempts = 3;
    private static readonly TimeSpan BaseBackoff = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.IsInline)
        {
            logger.LogInformation(
                "ReadModelProjectionWorker disabled (Analytics:ProjectionMode=Inline); events project directly.");
            return;
        }

        logger.LogInformation("ReadModelProjectionWorker started.");

        while (true)
        {
            ReadModelJob job;
            try
            {
                job = await queue.ReadAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("ReadModelProjectionWorker stopping.");
                return;
            }

            try
            {
                await ProcessJobAsync(job, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                logger.LogInformation("ReadModelProjectionWorker stopping.");
                return;
            }
        }
    }

    /// <summary>
    /// Projects one job in its own scope, retrying up to <see cref="MaxAttempts"/>
    /// times with a small backoff. A job that fails the last attempt is logged
    /// and recorded in the projection checkpoint; the worker continues with the
    /// next job.
    /// </summary>
    private async Task ProcessJobAsync(ReadModelJob job, CancellationToken stoppingToken)
    {
        Exception? lastException = null;

        for (int attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            try
            {
                await ProjectInScopeAsync(job, stoppingToken);
                return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                lastException = ex;
                logger.LogWarning(ex,
                    "Projection for '{Projection}' failed (attempt {Attempt}/{Max}).",
                    job.ProjectionName, attempt, MaxAttempts);

                if (attempt < MaxAttempts)
                {
                    await Task.Delay(BaseBackoff * attempt, stoppingToken);
                }
            }
        }

        logger.LogError(lastException,
            "Projection for '{Projection}' failed after {Max} attempts; error recorded in the checkpoint, continuing.",
            job.ProjectionName, MaxAttempts);

        await RecordLastErrorAsync(job.ProjectionName, lastException?.Message, stoppingToken);
    }

    /// <summary>Creates a scope and dispatches the job to the projector.</summary>
    private async Task ProjectInScopeAsync(ReadModelJob job, CancellationToken stoppingToken)
    {
        using var scope = scopeFactory.CreateScope();
        var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();

        switch (job)
        {
            case ProjectItemJob itemJob:
                await projector.ProjectItemAsync(itemJob.Data);
                break;
            case ProjectWarehouseJob warehouseJob:
                await projector.ProjectWarehouseAsync(warehouseJob.Data);
                break;
            case ProjectStockLevelJob stockLevelJob:
                await projector.ProjectStockLevelAsync(stockLevelJob.Data);
                break;
            case ProjectOrderJob orderJob:
                await projector.ProjectOrderAsync(orderJob.Data);
                break;
            case ProjectOrderStatusJob orderStatusJob:
                await projector.ProjectOrderStatusAsync(orderStatusJob.Data);
                break;
            case ProjectMovementJob movementJob:
                await projector.ProjectMovementAsync(movementJob.Data, stoppingToken);
                break;
            default:
                // A future job type must never be silently dropped: log it so
                // the gap is visible in the worker's logs.
                logger.LogWarning(
                    "Unknown projection job type '{JobType}'; ignored.", job.GetType().Name);
                break;
        }
    }

    /// <summary>
    /// Records the failure in the projection's checkpoint (same pattern as the
    /// queue's degraded mark). Never throws: the worker must keep running.
    /// </summary>
    private async Task RecordLastErrorAsync(
        string projectionName, string? errorMessage, CancellationToken stoppingToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var checkpoint = await db.ProjectionCheckpoints
                .FirstOrDefaultAsync(c => c.Name == projectionName);

            if (checkpoint is null)
            {
                logger.LogWarning(
                    "No checkpoint found for projection '{Projection}'; cannot record the error.",
                    projectionName);
                return;
            }

            checkpoint.LastError =
                $"Projection failed at {DateTime.UtcNow:O}: {errorMessage ?? "unknown error"}";
            checkpoint.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down; nothing to record.
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record LastError for projection '{Projection}'.", projectionName);
        }
    }
}

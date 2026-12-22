using ERP.Contracts.Inventory;
using ERP.Modules.Analytics;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Core.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.API.BackgroundServices;

/// <summary>
/// Safety-net sweeper for the stock-movement facts (Stage 22, Step 4; rewritten
/// by Stage 31 Крок 3). A <see cref="PeriodicTimer"/> fires every
/// <c>Analytics:MovementPollSeconds</c>; each tick replays the
/// <c>StockMovementRecorded</c> journal rows written after the movements
/// checkpoint watermark (<c>ProjectionCheckpoint.LastSourceAt</c>) into the
/// movements read model through the payload projector. This catches facts that
/// were missed — for example a job dropped because the queue was full, or a
/// consumer that failed to project. Each tick runs in its own DI scope; a
/// failed sweep is logged and retried on the next tick — the timer must never
/// stop.
/// <para>
/// Disabled when <c>Analytics:MovementPollSeconds</c> is &lt;= 0 (the
/// integration-test configuration). It runs in both projection modes: in
/// Inline mode the events project directly, and this sweep only covers the
/// facts that were missed. The watermark read uses single-cursor
/// (strictly-after) journal semantics: boundary rows may repeat across ticks
/// and the projector is idempotent by <c>MovementId</c>. A null watermark
/// (uninitialized projection) replays from the beginning, so the sweep doubles
/// as a self-healing drain until a rebuild marks the projection.
/// </para>
/// <para>
/// Residual window: concurrent publishers can insert a journal row whose
/// <c>OccurredAt</c> is earlier than an already-passed watermark (clock/write
/// interleaving); the strictly-after sweep will not see it again until a
/// rebuild replays the whole journal. The window is tiny (in-process publish
/// ≈ insert) and live delivery remains the primary path.
/// </para>
/// </summary>
public class StockMovementProjectionWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<AnalyticsOptions> options,
    ILogger<StockMovementProjectionWorker> logger) : BackgroundService
{
    private const int SweepBatchSize = 200;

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
                // WaitForNextTickAsync returns false only when the timer is
                // stopped; cancellation surfaces as OperationCanceledException.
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
                await SweepAsync(stoppingToken);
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

    /// <summary>
    /// Replays the movements journal after the watermark in its own scope and
    /// advances the checkpoint watermark to the newest processed row.
    /// </summary>
    private async Task SweepAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var journal = scope.ServiceProvider.GetRequiredService<IIntegrationEventJournal>();
        var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();

        var checkpoint = await db.ProjectionCheckpoints
            .FirstOrDefaultAsync(
                c => c.Name == ProjectionNames.StockMovements, stoppingToken);

        // First page: single-cursor (strictly-after) read from the watermark.
        // Following pages: exact keyset on the last row of the previous page.
        DateTime? cursorAt = checkpoint?.LastSourceAt;
        Guid? cursorId = null;

        var sawRow = false;
        var projected = 0;
        var maxMovementId = 0;
        var newWatermark = default(DateTime);

        while (true)
        {
            stoppingToken.ThrowIfCancellationRequested();

            var page = await journal.ReadByTypesAsync(
                ContractProjectionMapper.StockMovementTypes,
                cursorAt,
                cursorId,
                SweepBatchSize,
                stoppingToken);

            if (page.Count == 0)
            {
                break;
            }

            foreach (var row in page)
            {
                // Rows are ordered by (OccurredAt, Id): the last row of the
                // page is the newest moment seen so far.
                sawRow = true;
                newWatermark = row.OccurredAt;

                var payload = JournalPayloadReader.Read<StockMovementRecordedIntegrationEvent>(row, logger);
                if (payload is null)
                {
                    continue;
                }

                var data = ContractProjectionMapper.ToMovementData(payload);
                if (data is null)
                {
                    continue;
                }

                await projector.ProjectMovementAsync(data, stoppingToken);
                projected++;

                if (data.MovementId > maxMovementId)
                {
                    maxMovementId = data.MovementId;
                }
            }

            var last = page[^1];
            cursorAt = last.OccurredAt;
            cursorId = last.Id;

            if (page.Count < SweepBatchSize)
            {
                break;
            }
        }

        if (!sawRow)
        {
            return;
        }

        if (checkpoint is null)
        {
            // The migration seeds the rows; a missing row is a data error -
            // recreate it so the sweep can still record its watermark.
            checkpoint = new ProjectionCheckpoint { Name = ProjectionNames.StockMovements };
            db.ProjectionCheckpoints.Add(checkpoint);
        }

        checkpoint.LastSourceAt = newWatermark;
        if (maxMovementId > 0)
        {
            checkpoint.LastSourceId = maxMovementId;
        }

        checkpoint.LastSuccessAt = DateTime.UtcNow;
        checkpoint.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(stoppingToken);

        logger.LogDebug(
            "Movement safety-net sweep projected {Count} movement fact(s) up to watermark {Watermark}.",
            projected, newWatermark);
    }
}

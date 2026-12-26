using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the stock-level read model for a (warehouse, item) pair when
/// Inventory publishes <see cref="StockLevelChangedEvent"/> (Stage 22, Step 4).
/// Since Stage 31 Крок 3 the event carries the absolute post-change quantity
/// and the handler projects from the payload alone — no source re-read. A null
/// quantity marks a pre-Крок-3 journal row whose payload is insufficient: the
/// projection is skipped (rebuild/reconcile repair it) instead of applying a
/// wrong level. Movements are no longer drained here — they travel as
/// <see cref="StockMovementRecordedEvent"/> facts. The event is published
/// after the inventory write commits; a projection failure is logged and never
/// turns the request into an HTTP 500.
/// </summary>
public class StockLevelChangedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<StockLevelChangedEventHandler> logger)
    : INotificationHandler<StockLevelChangedEvent>
{
    public async Task Handle(StockLevelChangedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            if (notification.Quantity is not int quantity)
            {
                logger.LogDebug(
                    "StockLevelChangedEvent for warehouse {WarehouseId}, item {ItemId} carries no quantity (legacy row); projection skipped.",
                    notification.WarehouseId, notification.ItemId);
                return;
            }

            var data = new StockLevelProjectionData(
                notification.WarehouseId, notification.ItemId, quantity);

            if (options.Value.IsInline)
            {
                await projector.ProjectStockLevelAsync(data);
            }
            else
            {
                queue.TryEnqueue(new ProjectStockLevelJob(data));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock level {WarehouseId}/{ItemId}.",
                notification.WarehouseId, notification.ItemId);
        }
    }
}

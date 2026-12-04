using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the stock-level read model for a (warehouse, item) pair when
/// Inventory publishes <see cref="StockLevelChangedEvent"/> (Stage 22, Step 4),
/// and drains the pending stock-movement journal so the movements read model
/// stays in step. The event carries only the key — the projector re-reads the
/// absolute quantity from <c>inventory.Stocks</c>, so a replayed event can
/// never resurrect an old quantity. The event is published after the inventory
/// write commits; a projection failure is logged and never turns the request
/// into an HTTP 500.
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
            if (options.Value.IsInline)
            {
                await projector.ProjectStockLevelAsync(notification.WarehouseId, notification.ItemId);
                await projector.ProjectPendingMovementsAsync();
            }
            else
            {
                queue.TryEnqueue(new ProjectStockLevelJob(notification.WarehouseId, notification.ItemId));
                queue.TryEnqueue(new ProjectMovementsJob());
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock level {WarehouseId}/{ItemId} and pending movements.",
                notification.WarehouseId,
                notification.ItemId);
        }
    }
}

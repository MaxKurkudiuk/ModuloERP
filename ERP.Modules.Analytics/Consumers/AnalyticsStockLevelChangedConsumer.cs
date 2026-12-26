using ERP.Contracts.Inventory;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="StockLevelChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the stock-level read model for the
/// (warehouse, item) pair from the event payload, mirroring the legacy
/// MediatR handler. Since Stage 31 Крок 3 the contract carries the absolute
/// post-change quantity — the projector reads no source. A null quantity
/// marks a pre-Крок-3 journal row: the projection is skipped (log + ack)
/// instead of applying a wrong level; rebuild/reconcile repair it. Movements
/// are no longer drained here — they travel as
/// <see cref="StockMovementRecordedIntegrationEvent"/> facts. Direct
/// projection, no in-process queue; failures are logged and acked.
/// </summary>
public class AnalyticsStockLevelChangedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsStockLevelChangedConsumer> logger)
    : IConsumer<StockLevelChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<StockLevelChangedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            var data = ContractProjectionMapper.ToStockLevelData(message);
            if (data is null)
            {
                logger.LogDebug(
                    "StockLevelChangedIntegrationEvent for warehouse {WarehouseId}, item {ItemId} carries no quantity (legacy row); projection skipped.",
                    message.WarehouseId, message.ItemId);
                return;
            }

            await projector.ProjectStockLevelAsync(data);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock level {WarehouseId}/{ItemId}.",
                message.WarehouseId, message.ItemId);
        }
    }
}

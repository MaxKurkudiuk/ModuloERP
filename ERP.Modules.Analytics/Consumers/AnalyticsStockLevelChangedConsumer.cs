using ERP.Contracts.Inventory;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="StockLevelChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the stock-level read model for the
/// (warehouse, item) pair and drains the pending stock-movement journal,
/// mirroring the legacy MediatR handler. The event carries only the key —
/// the projector re-reads the absolute quantity from inventory.Stocks, so a
/// replayed event can never resurrect an old quantity. Direct projection,
/// no in-process queue; failures are logged and acked.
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
            await projector.ProjectStockLevelAsync(message.WarehouseId, message.ItemId);
            await projector.ProjectPendingMovementsAsync(context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock level {WarehouseId}/{ItemId} and pending movements.",
                message.WarehouseId, message.ItemId);
        }
    }
}

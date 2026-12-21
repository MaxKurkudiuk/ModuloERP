using ERP.Contracts.Purchasing;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="PurchaseOrderReceivedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the stock-level read models for every line of
/// the receipt and drains the pending stock-movement journal, mirroring the
/// legacy MediatR handler. Ordering against the Inventory receipt consumer is
/// not guaranteed (the broker does not order across queues): the projection
/// re-reads the absolute state, so a stale stock level self-heals on the next
/// event or the safety-net sweep. Direct projection, no in-process queue;
/// failures are logged and acked.
/// </summary>
public class AnalyticsPurchaseOrderReceivedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsPurchaseOrderReceivedConsumer> logger)
    : IConsumer<PurchaseOrderReceivedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<PurchaseOrderReceivedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            foreach (var item in message.Items)
            {
                await projector.ProjectStockLevelAsync(message.WarehouseId, item.ItemId);
            }
            await projector.ProjectPendingMovementsAsync(context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock levels for purchase order {Number} ({PurchaseOrderId}) and pending movements.",
                message.Number, message.PurchaseOrderId);
        }
    }
}

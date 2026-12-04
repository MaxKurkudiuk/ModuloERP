using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the stock-level read models for every line of a received purchase
/// order when Purchasing publishes <see cref="PurchaseOrderReceivedEvent"/>
/// (Stage 22, Step 4), and drains the pending stock-movement journal so the
/// inbound movements land in the movements read model. Inventory posts the
/// inbound movements in its own handler, which is registered before the
/// analytics assembly, so the stock levels are projected after the receipt is
/// posted. The event is published after the purchasing write commits; a
/// projection failure is logged and never turns the request into an HTTP 500.
/// </summary>
public class PurchaseOrderReceivedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<PurchaseOrderReceivedEventHandler> logger)
    : INotificationHandler<PurchaseOrderReceivedEvent>
{
    public async Task Handle(PurchaseOrderReceivedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            if (options.Value.IsInline)
            {
                foreach (var item in notification.Items)
                {
                    await projector.ProjectStockLevelAsync(notification.WarehouseId, item.ItemId);
                }
                await projector.ProjectPendingMovementsAsync();
            }
            else
            {
                foreach (var item in notification.Items)
                {
                    queue.TryEnqueue(new ProjectStockLevelJob(notification.WarehouseId, item.ItemId));
                }
                queue.TryEnqueue(new ProjectMovementsJob());
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project stock levels for purchase order {Number} ({PurchaseOrderId}) and pending movements.",
                notification.Number,
                notification.PurchaseOrderId);
        }
    }
}

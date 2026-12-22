using ERP.Contracts.Purchasing;
using ERP.Modules.Inventory.Services;
using MassTransit;

namespace ERP.Modules.Inventory.Consumers;

/// <summary>
/// Integration consumer for <see cref="PurchaseOrderReceivedIntegrationEvent"/>
/// (Stage 30 Крок 5): posts the receipt's inbound stock via
/// <see cref="IStockReceiptService"/>, the same implementation the legacy
/// MediatR handler uses.
/// <para>
/// Idempotency key: the "PO-{purchaseOrderId}" movement Reference — a
/// redelivered receipt event (or /repost) is a no-op; the unique
/// (Reference, ItemId) index guards the race between simultaneous deliveries.
/// </para>
/// <para>
/// Error policy: failures propagate (same as the legacy handler, whose retries
/// ride the Stage 23 outbox) — MassTransit retries and eventually dead-letters.
/// </para>
/// </summary>
public class InventoryPurchaseOrderReceivedConsumer(IStockReceiptService stockReceipt)
    : IConsumer<PurchaseOrderReceivedIntegrationEvent>
{
    public Task Consume(ConsumeContext<PurchaseOrderReceivedIntegrationEvent> context)
    {
        var message = context.Message;

        return stockReceipt.PostReceivedAsync(
            message.PurchaseOrderId,
            message.WarehouseId,
            message.ReceivedBy,
            message.Items.Select(i => new StockReceiptLine(i.ItemId, i.Quantity)).ToList(),
            context.CancellationToken);
    }
}

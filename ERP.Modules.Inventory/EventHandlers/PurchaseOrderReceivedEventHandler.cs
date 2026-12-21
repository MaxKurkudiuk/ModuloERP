using ERP.Core.Events;
using ERP.Modules.Inventory.Services;
using MediatR;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="PurchaseOrderReceivedEvent"/> (Stage 20.4):
/// delegates to <see cref="IStockReceiptService"/>, the same implementation the
/// Крок 5 integration consumer calls. Idempotent per document via the
/// "PO-{id}" movement Reference.
/// </summary>
public class PurchaseOrderReceivedEventHandler(IStockReceiptService stockReceipt)
    : INotificationHandler<PurchaseOrderReceivedEvent>
{
    public Task Handle(PurchaseOrderReceivedEvent notification, CancellationToken cancellationToken) =>
        stockReceipt.PostReceivedAsync(
            notification.PurchaseOrderId,
            notification.WarehouseId,
            notification.ReceivedBy,
            notification.Items.Select(i => new StockReceiptLine(i.ItemId, i.Quantity)).ToList(),
            cancellationToken);
}

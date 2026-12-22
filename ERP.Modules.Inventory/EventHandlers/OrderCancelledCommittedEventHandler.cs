using ERP.Core.Events;
using ERP.Modules.Inventory.Services;
using MediatR;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Stage 31 Крок 3: the MediatR half of the cancellation fact cascade — the
/// InProcess/Dual counterpart of <see cref="Consumers.InventoryOrderCancelledConsumer"/>.
/// The stock return itself already happened in-transaction
/// (OrderCancelledEventHandler); the service call here is an idempotent
/// no-op guard, and the publication sends the ORD-{orderId} movement facts +
/// absolute levels. WarehouseId/Items travel on the event since Крок 3
/// (additive bridge change).
/// <para>
/// A publication failure propagates to the journal retry; the cancellation is
/// committed and unaffected. Dual mode runs this handler AND the consumer —
/// both publish; the facts are idempotent.
/// </para>
/// </summary>
public class OrderCancelledCommittedEventHandler(
    IStockReturnService stockReturn,
    IOrderStockFactsPublisher stockFacts)
    : INotificationHandler<OrderCancelledCommittedEvent>
{
    public async Task Handle(OrderCancelledCommittedEvent notification, CancellationToken cancellationToken)
    {
        await stockReturn.ReturnOrderStockAsync(
            notification.OrderId,
            notification.WarehouseId,
            notification.Items.Select(i => new StockReturnLine(i.ItemId, i.Quantity)).ToList(),
            cancellationToken);

        await stockFacts.PublishCancellationFactsAsync(
            notification.OrderId,
            notification.WarehouseId,
            notification.Items.Select(i => i.ItemId).ToList(),
            cancellationToken);
    }
}

using ERP.Core.Events;
using ERP.Modules.Inventory.Services;
using MediatR;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="OrderCancelledEvent"/> (compensation for
/// OrderCreatedEvent): delegates to <see cref="IStockReturnService"/>, the same
/// implementation the Крок 5 integration consumer calls. A missing warehouse still
/// throws KeyNotFound, which aborts the Sales cancellation transaction (404);
/// missing stock rows are recreated by the service.
/// </summary>
public class OrderCancelledEventHandler(IStockReturnService stockReturn)
    : INotificationHandler<OrderCancelledEvent>
{
    public Task Handle(OrderCancelledEvent notification, CancellationToken cancellationToken) =>
        stockReturn.ReturnOrderStockAsync(
            notification.OrderId,
            notification.WarehouseId,
            notification.Items.Select(i => new StockReturnLine(i.ItemId, i.Quantity)).ToList(),
            cancellationToken);
}

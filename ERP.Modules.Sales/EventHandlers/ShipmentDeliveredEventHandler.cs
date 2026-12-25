using ERP.Core.Events;
using ERP.Core.Exceptions;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.EventHandlers;

/// <summary>
/// In-process counterpart of <see cref="SalesShipmentDeliveredConsumer"/>
/// (Stage 31 Крок 4): attempts the order's Shipped transition through
/// <see cref="ISalesService.UpdateOrderStatusAsync"/> when the bridge
/// delivers the fact without a bus. Dual runs both halves — the
/// same-status no-op in UpdateOrderStatusAsync makes the double application
/// harmless. Error policy mirrors the consumer: a missing order and a
/// transition-rule rejection (a non-Paid order cannot ship yet — expected,
/// not an alarm) are data, logged and skipped; anything else propagates so
/// the outbox processor retries the row.
/// </summary>
public class ShipmentDeliveredEventHandler(
    ISalesService sales,
    ILogger<ShipmentDeliveredEventHandler> logger) : INotificationHandler<ShipmentDeliveredEvent>
{
    public async Task Handle(ShipmentDeliveredEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            await sales.UpdateOrderStatusAsync(notification.OrderId, OrderStatus.Shipped);
            logger.LogInformation(
                "Замовлення {OrderId} переведено у Shipped після доставки відвантаження {ShipmentId}.",
                notification.OrderId, notification.ShipmentId);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск переходу у Shipped для відвантаження {ShipmentId}.",
                notification.OrderId, notification.ShipmentId);
        }
        catch (InvalidOrderStatusTransitionException)
        {
            logger.LogInformation(
                "Замовлення {OrderId} не переведено у Shipped: поточний статус не дозволяє цей перехід (відвантаження {ShipmentId}).",
                notification.OrderId, notification.ShipmentId);
        }
    }
}

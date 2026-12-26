using ERP.Contracts.Delivery;
using ERP.Core.Exceptions;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Consumers;

/// <summary>
/// Integration consumer for <see cref="ShipmentDeliveredIntegrationEvent"/>
/// (Stage 31 Крок 4): attempts the order's Shipped transition through
/// <see cref="ISalesService.UpdateOrderStatusAsync"/> — the guard Delivery
/// used to call around directly. A non-Paid order cannot ship yet (Pending):
/// the transition-rule rejection is expected, not an alarm — the manager can
/// still ship manually once the payment lands — so it stays at information
/// level. The same-status no-op makes repeated Delivered polls harmless.
/// <para>
/// Error policy: a missing order and a transition-rule rejection are data
/// (log + ack); anything else propagates so MassTransit retries and eventually
/// dead-letters.
/// </para>
/// <para>
/// The bridge-delivered counterpart <c>ShipmentDeliveredEventHandler</c>
/// attempts the same transition through MediatR when no bus runs; Dual runs
/// both halves — the same-status no-op keeps the double application harmless.
/// </para>
/// </summary>
public class SalesShipmentDeliveredConsumer(
    ISalesService sales,
    ILogger<SalesShipmentDeliveredConsumer> logger)
    : IConsumer<ShipmentDeliveredIntegrationEvent>
{
    public async Task Consume(ConsumeContext<ShipmentDeliveredIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await sales.UpdateOrderStatusAsync(message.OrderId, OrderStatus.Shipped);
            logger.LogInformation(
                "Замовлення {OrderId} переведено у Shipped після доставки відвантаження {ShipmentId}.",
                message.OrderId, message.ShipmentId);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск переходу у Shipped для відвантаження {ShipmentId}.",
                message.OrderId, message.ShipmentId);
        }
        catch (InvalidOrderStatusTransitionException)
        {
            logger.LogInformation(
                "Замовлення {OrderId} не переведено у Shipped: поточний статус не дозволяє цей перехід (відвантаження {ShipmentId}).",
                message.OrderId, message.ShipmentId);
        }
    }
}
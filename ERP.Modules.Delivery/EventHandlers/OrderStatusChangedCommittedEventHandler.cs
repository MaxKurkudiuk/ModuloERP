using ERP.Core.Events;
using ERP.Modules.Delivery.Services;
using MediatR;

namespace ERP.Modules.Delivery.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="OrderStatusChangedCommittedEvent"/>
/// (Stage 28 step 4): delegates the shipment advance to
/// <see cref="IShipmentStatusService"/>, the same implementation the Крок 5
/// integration consumer calls. The event arrives through the Stage 23 outbox,
/// so an unexpected DB failure is rethrown for the automatic retry.
/// </summary>
public class OrderStatusChangedCommittedEventHandler(
    IShipmentStatusService shipmentStatus)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    public Task Handle(
        OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken) =>
        shipmentStatus.ApplyOrderStatusChangedAsync(
            notification.OrderId, notification.NewStatus, cancellationToken);
}

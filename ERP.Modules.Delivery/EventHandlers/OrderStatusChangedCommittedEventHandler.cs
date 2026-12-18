using ERP.Core.Events;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Delivery.EventHandlers;

/// <summary>
/// Advances the order's shipment when Sales commits a transition to Shipped
/// (Stage 28 step 4). A shipment still in Created means the goods left the
/// warehouse, so it moves to InTransit locally - no carrier call and no
/// tracking row (that table stays pure carrier data). InTransit/Delivered/
/// Exception/Cancelled already reflect the road state and are never touched,
/// so the automatic Delivered -> Shipped path (which syncs the shipment first)
/// cannot loop or regress. The event arrives through the Stage 23 outbox, so
/// an unexpected DB failure is rethrown for the automatic retry.
/// </summary>
public class OrderStatusChangedCommittedEventHandler(
    DeliveryDbContext deliveryDb,
    ILogger<OrderStatusChangedCommittedEventHandler> logger)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    private readonly DeliveryDbContext _deliveryDb = deliveryDb;
    private readonly ILogger<OrderStatusChangedCommittedEventHandler> _logger = logger;

    public async Task Handle(OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<OrderStatus>(notification.NewStatus, ignoreCase: true, out var newStatus)
            || newStatus != OrderStatus.Shipped)
        {
            return;
        }

        // The order may have no shipment at all (self-delivery, or the ТТН is
        // not created yet): there is nothing to advance.
        var shipment = await _deliveryDb.Shipments
            .FirstOrDefaultAsync(s => s.OrderId == notification.OrderId, cancellationToken);
        if (shipment is null)
        {
            return;
        }

        // Created is the only status this handler advances; anything further
        // down the road is already accurate (or terminal).
        if (shipment.Status != ShipmentStatus.Created)
        {
            return;
        }

        shipment.Status = ShipmentStatus.InTransit;
        shipment.UpdatedAt = DateTime.UtcNow;
        await _deliveryDb.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Відвантаження {ShipmentId} переведено в InTransit: замовлення {OrderId} отримало статус Shipped.",
            shipment.Id, notification.OrderId);
    }
}

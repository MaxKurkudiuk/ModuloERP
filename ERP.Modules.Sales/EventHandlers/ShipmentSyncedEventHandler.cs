using ERP.Core.Events;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.EventHandlers;

/// <summary>
/// In-process counterpart of <see cref="SalesShipmentSyncedConsumer"/>
/// (Stage 31 Крок 4): applies the delivery mirror onto the order when the
/// journal fact arrives through the integration-event bridge (InProcess mode
/// and the MediatR half of Dual), where the bus never runs. Dual runs both
/// halves — the absolute field write keyed by OrderId makes the double
/// application a restatement, never a conflict (the documented Dual-mode
/// contract).
/// <para>
/// Error policy mirrors the consumer exactly: an unknown DeliveryStatus
/// string is logged and skipped (ADR 0004 §4 — visible, never silent); a
/// missing order is data (log + skip — a retry cannot recreate it).
/// Anything else propagates so the outbox processor retries the row.
/// </para>
/// </summary>
public class ShipmentSyncedEventHandler(
    ISalesService sales,
    ILogger<ShipmentSyncedEventHandler> logger) : INotificationHandler<ShipmentSyncedEvent>
{
    public async Task Handle(ShipmentSyncedEvent notification, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<DeliveryStatus>(notification.DeliveryStatus, ignoreCase: true, out var deliveryStatus))
        {
            logger.LogWarning(
                "Невідомий статус доставки '{Status}' у події синхронізації ТТН для замовлення {OrderId}; пропуск.",
                notification.DeliveryStatus, notification.OrderId);
            return;
        }

        try
        {
            await sales.UpdateOrderDeliveryAsync(
                notification.OrderId, notification.TrackingNumber, notification.ProviderId,
                notification.DeliveryCost, deliveryStatus, null);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск дзеркала доставки для ТТН {TrackingNumber}.",
                notification.OrderId, notification.TrackingNumber);
        }
    }
}

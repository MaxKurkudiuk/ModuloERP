using ERP.Contracts.Delivery;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Consumers;

/// <summary>
/// Integration consumer for <see cref="ShipmentSyncedIntegrationEvent"/>
/// (Stage 31 Крок 4): mirrors the shipment's delivery fields onto the order
/// through <see cref="ISalesService.UpdateOrderDeliveryAsync"/> — the
/// Sales-internal method Delivery called directly inside its own transaction
/// before the decoupling. The mirror is eventually consistent now: the
/// shipment commits first, the fact rides the journal, and a missed mirror
/// self-heals through the delivery <c>/sync</c> endpoint.
/// <para>
/// Idempotency: the mirror is an absolute field write keyed by OrderId — a
/// redelivered event re-states the same values. <c>shippedAt</c> stays null
/// here on purpose: the ShippedAt stamp belongs to the Shipped transition
/// (see <see cref="SalesShipmentDeliveredConsumer"/>).
/// </para>
/// <para>
/// Error policy: an unknown DeliveryStatus string is logged and skipped
/// (ADR 0004 §4 — visible, never silent); a missing order is data (log + ack —
/// a retry cannot recreate it); anything else propagates so MassTransit
/// retries and eventually dead-letters.
/// </para>
/// <para>
/// The bridge-delivered counterpart <c>ShipmentSyncedEventHandler</c> applies
/// the same fact through MediatR when no bus runs (InProcess and the Dual
/// MediatR half); Dual runs both halves — idempotent by design (absolute
/// write keyed by OrderId).
/// </para>
/// </summary>
public class SalesShipmentSyncedConsumer(
    ISalesService sales,
    ILogger<SalesShipmentSyncedConsumer> logger)
    : IConsumer<ShipmentSyncedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<ShipmentSyncedIntegrationEvent> context)
    {
        var message = context.Message;

        if (!Enum.TryParse<DeliveryStatus>(message.DeliveryStatus, ignoreCase: true, out var deliveryStatus))
        {
            logger.LogWarning(
                "Невідомий статус доставки '{Status}' у події синхронізації ТТН для замовлення {OrderId}; пропуск.",
                message.DeliveryStatus, message.OrderId);
            return;
        }

        try
        {
            await sales.UpdateOrderDeliveryAsync(
                message.OrderId, message.TrackingNumber, message.ProviderId,
                message.DeliveryCost, deliveryStatus, null);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск дзеркала доставки для ТТН {TrackingNumber}.",
                message.OrderId, message.TrackingNumber);
        }
    }
}
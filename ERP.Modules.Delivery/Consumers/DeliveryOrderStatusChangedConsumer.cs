using ERP.Contracts.Sales;
using ERP.Modules.Delivery.Services;
using MassTransit;

namespace ERP.Modules.Delivery.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderStatusChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): advances the order's shipment when Sales commits a
/// transition to Shipped via <see cref="IShipmentStatusService"/>, the same
/// implementation the legacy MediatR handler uses.
/// <para>
/// Idempotency: only a <c>Created</c> shipment advances (to <c>InTransit</c>);
/// any further road state is never touched, so a redelivered event is a
/// no-op and cannot regress the shipment.
/// </para>
/// <para>
/// Error policy: failures propagate (same as the legacy handler, whose
/// retries ride the Stage 23 outbox) — MassTransit retries them.
/// </para>
/// </summary>
public class DeliveryOrderStatusChangedConsumer(IShipmentStatusService shipmentStatus)
    : IConsumer<OrderStatusChangedIntegrationEvent>
{
    public Task Consume(ConsumeContext<OrderStatusChangedIntegrationEvent> context) =>
        shipmentStatus.ApplyOrderStatusChangedAsync(
            context.Message.OrderId, context.Message.NewStatus, context.CancellationToken);
}

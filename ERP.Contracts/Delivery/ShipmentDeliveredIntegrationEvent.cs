using ERP.Contracts.Common;

namespace ERP.Contracts.Delivery;

/// <summary>
/// Published by Delivery when the carrier reports a shipment as Delivered —
/// Stage 31 Крок 4. The fact is applied by <c>SalesShipmentDeliveredConsumer</c>
/// (bus modes) and by the bridge-delivered <c>ShipmentDeliveredEventHandler</c>
/// (InProcess and the Dual MediatR half); both attempt the order's Shipped
/// transition through <c>ISalesService.UpdateOrderStatusAsync</c>, so Sales
/// keeps its own transition guard: a non-Paid order (e.g. Pending) is simply
/// left alone (expected, not an alarm). Repeated Delivered polls republish
/// the fact; the same-status no-op on the Sales side keeps them harmless.
/// <para>
/// OccurredAt = the sync moment Delivery observed the report (the carrier's
/// own timestamp is not trusted as a fact moment); the ShippedAt stamp is
/// placed by the Sales transition itself.
/// </para>
/// </summary>
public sealed record ShipmentDeliveredIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int ShipmentId { get; init; }
}
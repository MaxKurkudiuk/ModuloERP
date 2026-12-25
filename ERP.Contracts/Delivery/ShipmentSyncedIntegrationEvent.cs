using ERP.Contracts.Common;

namespace ERP.Contracts.Delivery;

/// <summary>
/// Published by Delivery after a shipment is created or its carrier status is
/// synced — Stage 31 Крок 4 replaces the synchronous <c>ISalesService.
/// UpdateOrderDeliveryAsync</c> call Delivery used to make inside its own
/// transaction. <c>SalesShipmentSyncedConsumer</c> applies the fields onto the
/// order through Sales' own narrow write method.
/// <para>
/// The mirror is eventually consistent: the shipment rows commit first and
/// the fact is journaled post-commit (decision D3). It is applied by
/// <c>SalesShipmentSyncedConsumer</c> (bus modes) and by the bridge-delivered
/// <c>ShipmentSyncedEventHandler</c> (InProcess and the Dual MediatR half),
/// so a slow or failed mirror self-heals through the delivery <c>/sync</c>
/// endpoint — its sweep republishes every non-terminal shipment.
/// </para>
/// OccurredAt = the sync moment.
/// </summary>
public sealed record ShipmentSyncedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public string TrackingNumber { get; init; } = string.Empty;
    public int ProviderId { get; init; }
    public decimal DeliveryCost { get; init; }

    /// <summary>
    /// Sales <c>DeliveryStatus</c> member name ("Created"/"InTransit"/
    /// "Delivered"/"Exception"/"Cancelled"). The contract carries the string
    /// so no module enum crosses the boundary; the consumer logs and skips an
    /// unknown value (ADR 0004 §4 — visible, never silent).
    /// </summary>
    public string DeliveryStatus { get; init; } = string.Empty;
}
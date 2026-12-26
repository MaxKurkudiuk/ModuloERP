using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Legacy in-process counterpart of
/// <see cref="ERP.Contracts.Delivery.ShipmentDeliveredIntegrationEvent"/>
/// (Stage 31 Крок 4): the Sales handler attempts the order's Shipped
/// transition through its own AllowedTransitions guard when the bridge
/// delivers the fact in InProcess mode and the MediatR half of Dual (the bus
/// half runs the consumer counterpart there). OccurredAt = the sync moment
/// Delivery observed the carrier report. Immutable: an event is a fact and
/// must not change after publishing.
/// </summary>
public sealed record ShipmentDeliveredEvent : INotification
{
    public int OrderId { get; init; }
    public int ShipmentId { get; init; }
    public DateTime OccurredAt { get; init; }
}

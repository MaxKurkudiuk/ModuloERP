using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Legacy in-process counterpart of
/// <see cref="ERP.Contracts.Delivery.ShipmentSyncedIntegrationEvent"/>
/// (Stage 31 Крок 4). The contract is the published shape — Delivery journals
/// only the contract; this record is born from the integration-event bridge so
/// the InProcess and Dual MediatR halves apply the delivery mirror onto the
/// order without a bus (the same rationale as Крок 3's
/// <see cref="StockMovementRecordedEvent"/>). DeliveryStatus travels as a
/// string (the same boundary rule as the order-status events); the Sales
/// handler parses it and skips unknown values with a warning. OccurredAt =
/// the sync moment. Immutable: an event is a fact and must not change after
/// publishing.
/// </summary>
public sealed record ShipmentSyncedEvent : INotification
{
    public int OrderId { get; init; }
    public string TrackingNumber { get; init; } = string.Empty;
    public int ProviderId { get; init; }
    public decimal DeliveryCost { get; init; }
    public string DeliveryStatus { get; init; } = string.Empty;
    public DateTime OccurredAt { get; init; }
}

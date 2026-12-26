using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Legacy in-process counterpart of
/// <see cref="ERP.Contracts.Inventory.StockMovementRecordedIntegrationEvent"/>
/// (Stage 31 Крок 3). The contract is the published shape — Inventory journals
/// only the contract; this record is born from the integration-event bridge so
/// the InProcess and Dual MediatR halves deliver movements to the Analytics
/// projections without a bus. Type travels as a string (the same boundary rule
/// as the order-status events). OccurredAt/CreatedAt = the moment the
/// inventory.StockMovements journal row was created (the fact moment); the
/// outbox row carrying this event is written later, at publish time.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record StockMovementRecordedEvent : INotification
{
    public int MovementId { get; init; }
    public int SourceWarehouseId { get; init; }
    public int? TargetWarehouseId { get; init; }
    public int ItemId { get; init; }
    public string Type { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public string CreatedBy { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
    public string? Reference { get; init; }
    public DateTime OccurredAt { get; init; }
}

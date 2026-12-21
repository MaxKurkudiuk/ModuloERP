using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory after a journal row is appended (adjustment, transfer,
/// receipt, shipment). Consumer: Analytics (movements read model). Mirrors the
/// projection-relevant fields of the <c>StockMovement</c> entity; Type travels as
/// a string so the Inventory enum does not leak across the boundary (the same
/// rationale as the legacy order-status events). Transfer legs carry both
/// warehouse ids. OccurredAt = the journal row's creation moment.
/// </summary>
public sealed record StockMovementRecordedIntegrationEvent : IntegrationEvent
{
    public int MovementId { get; init; }
    public int SourceWarehouseId { get; init; }
    public int? TargetWarehouseId { get; init; }
    public int ItemId { get; init; }
    public string Type { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public string? Reference { get; init; }
}

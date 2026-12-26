using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory after a journal row is appended (adjustment, transfer,
/// receipt, order deduction, cancellation return). Consumer: Analytics
/// (movements read model). Activated by Stage 31 Крок 3: the contract was
/// dormant until then — the movements projection drained the source journal
/// directly, which Крок 3 removes. Mirrors the projection-relevant fields of
/// the <c>StockMovement</c> entity; Type travels as a string so the Inventory
/// enum does not leak across the boundary (the same rationale as the legacy
/// order-status events). Transfer legs carry both warehouse ids.
/// OccurredAt = the moment the inventory.StockMovements journal row was created
/// (the fact moment); the outbox row carrying this event is written later, at
/// publish time.
/// </summary>
public sealed record StockMovementRecordedIntegrationEvent : IntegrationEvent
{
    public int MovementId { get; init; }
    public int SourceWarehouseId { get; init; }
    public int? TargetWarehouseId { get; init; }
    public int ItemId { get; init; }
    public string Type { get; init; } = string.Empty;
    public int Quantity { get; init; }

    /// <summary>
    /// Journal-row author (a username or an order-actor string such as the
    /// «Замовлення #42» label). Added by Stage 31 Крок 3 — the movements read
    /// model mirrors the column.
    /// </summary>
    public string CreatedBy { get; init; } = string.Empty;

    public string? Reference { get; init; }
}

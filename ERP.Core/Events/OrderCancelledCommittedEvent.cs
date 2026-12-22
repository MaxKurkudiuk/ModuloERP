using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Sales when an order is cancelled and the transaction commits.
/// Mirrors <see cref="OrderCancelledEvent"/> but fires post-commit, so a rolled-back
/// cancellation never produces a premature invoice closure. Consumed by Finance
/// (invoice closure) and — since Stage 31 Крок 3 — by Inventory/Analytics, which
/// need the return detail to re-publish the stock-level and movement facts.
/// WarehouseId/Items were initially dropped by the integration-event bridge
/// (the closure semantics only needed the money fields); Крок 3 re-adds them as
/// an additive change — Finance ignores the new fields.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderCancelledCommittedEvent : INotification
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
    public bool WasPaid { get; init; }
    public decimal TotalAmount { get; init; }
    public List<OrderStockItem> Items { get; init; } = new();
    public DateTime CancelledAt { get; init; }
}

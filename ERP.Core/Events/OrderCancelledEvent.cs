using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by the Sales module when an order is cancelled.
/// Handled by the Inventory module, which returns the items to the warehouse
/// (compensation for <see cref="OrderCreatedEvent"/>).
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderCancelledEvent : INotification
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
    // A cancelled Paid order additionally needs a money refund
    // (flagged on the order; handled by the future Finance module).
    public bool WasPaid { get; init; }
    public decimal TotalAmount { get; init; }
    public List<OrderStockItem> Items { get; init; } = new();
}

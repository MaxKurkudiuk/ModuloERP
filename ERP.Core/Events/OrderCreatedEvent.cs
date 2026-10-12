using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by the Sales module after an order is saved.
/// Handled by the Inventory module, which decrements stock.
/// Sales never references Inventory directly (Stage 10).
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderCreatedEvent : INotification
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; } // З якого складу клієнт купує товар
    public List<OrderStockItem> Items { get; init; } = new();
}

public sealed record OrderStockItem
{
    public int ItemId { get; init; }
    public int Quantity { get; init; }
}

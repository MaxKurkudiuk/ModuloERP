using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by the Sales module after an order is saved.
/// Handled by the Inventory module, which decrements stock.
/// Sales never references Inventory directly (Stage 10).
/// </summary>
public class OrderCreatedEvent : INotification
{
    public int OrderId { get; set; }
    public int WarehouseId { get; set; } // З якого складу клієнт купує товар
    public List<OrderStockItem> Items { get; set; } = new();
}

public class OrderStockItem
{
    public int ItemId { get; set; }
    public int Quantity { get; set; }
}

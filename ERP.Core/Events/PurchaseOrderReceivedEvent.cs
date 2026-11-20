using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Purchasing after a purchase order is committed as Received
/// (Stage 20.4). Handled by Inventory, which posts inbound stock movements.
/// Published AFTER commit, so a failed handler never rolls back the receipt —
/// the API logs the failure and the order can be re-posted via /repost.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record PurchaseOrderReceivedEvent : INotification
{
    public int PurchaseOrderId { get; init; }
    public string Number { get; init; } = string.Empty;
    public int WarehouseId { get; init; }
    public string ReceivedBy { get; init; } = string.Empty;
    public DateTime ReceivedAt { get; init; }
    public List<PurchaseOrderReceivedItem> Items { get; init; } = new();
}

public sealed record PurchaseOrderReceivedItem
{
    public int ItemId { get; init; }
    public int Quantity { get; init; }
    // Carried for a future Finance posting; Inventory only needs the quantity.
    public decimal UnitCost { get; init; }
    public string Currency { get; init; } = "UAH";
}

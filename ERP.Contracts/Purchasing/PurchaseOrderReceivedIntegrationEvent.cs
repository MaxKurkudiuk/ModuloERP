using ERP.Contracts.Common;

namespace ERP.Contracts.Purchasing;

/// <summary>
/// Published by Purchasing after a purchase order commits as Received (Stage 20.4)
/// — integration counterpart of <c>ERP.Core.Events.PurchaseOrderReceivedEvent</c>.
/// Consumer: Inventory (inbound stock movements); the roadmap catalog also lists
/// Finance and Analytics (their wiring lands in Кроки 4–6). Published AFTER commit, so a
/// failed handler never rolls back the receipt — the API logs the failure and the
/// order can be re-posted via /repost. OccurredAt = the receipt moment (legacy
/// ReceivedAt).
/// </summary>
public sealed record PurchaseOrderReceivedIntegrationEvent : IntegrationEvent
{
    public int PurchaseOrderId { get; init; }
    public string Number { get; init; } = string.Empty;
    public int WarehouseId { get; init; }
    public string ReceivedBy { get; init; } = string.Empty;
    public List<PurchaseOrderReceivedItem> Items { get; init; } = new();
}

/// <summary>
/// Purchase-order line snapshot. Mirrors the legacy DTO: Inventory only needs the
/// quantity; UnitCost/Currency are carried for a future Finance posting.
/// </summary>
public sealed record PurchaseOrderReceivedItem
{
    public int ItemId { get; init; }
    public int Quantity { get; init; }
    public decimal UnitCost { get; init; }
    public string Currency { get; init; } = "UAH";
}

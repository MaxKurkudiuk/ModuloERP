using ERP.Contracts.Common;

namespace ERP.Contracts.Sales;

/// <summary>
/// Published by Sales after the order transaction commits — integration counterpart
/// of <c>ERP.Core.Events.OrderCommittedEvent</c> (Stages 10/21). Consumers:
/// Finance (automatic invoicing), CRM (revenue, points, RFM), Analytics
/// (projections). Mirrors the legacy payload so the Крок 4–6 publisher switch is
/// mechanical. OccurredAt = the commit moment; the legacy CreatedAt field is
/// intentionally absent — the order creation moment is carried by
/// OrderSubmittedIntegrationEvent.OccurredAt.
/// </summary>
public sealed record OrderCommittedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int UserId { get; init; }
    public int WarehouseId { get; init; }
    // Legacy serialized { name, phone } snapshot — Finance still parses it; the
    // typed CustomerName/CustomerPhone fields are the preferred source.
    public string CustomerInfo { get; init; } = string.Empty;
    public int? CustomerId { get; init; } // null for legacy orders
    public string CustomerName { get; init; } = string.Empty;
    public string CustomerPhone { get; init; } = string.Empty;
    public decimal Subtotal { get; init; }
    public decimal DiscountPercent { get; init; }
    public decimal DiscountAmount { get; init; }
    public int PointsRedeemed { get; init; }
    public decimal PointsDiscountAmount { get; init; }
    public decimal TotalAmount { get; init; }
    public List<OrderLineSnapshot> Items { get; init; } = new();
}

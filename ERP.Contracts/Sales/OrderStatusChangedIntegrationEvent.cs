using ERP.Contracts.Common;

namespace ERP.Contracts.Sales;

/// <summary>
/// Published by Sales after an order status change commits — integration counterpart
/// of <c>ERP.Core.Events.OrderStatusChangedCommittedEvent</c> (Stage 21). Covers
/// every later transition (Pending → Paid/Shipped/Cancelled, Paid → Shipped), which
/// is what CRM needs to accrue revenue, points and RFM metrics. Statuses travel as
/// strings so no module enum leaks across the boundary.
/// Consumers: Analytics, CRM, Delivery. OccurredAt = the transition moment.
/// </summary>
public sealed record OrderStatusChangedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int? CustomerId { get; init; } // null for legacy orders
    public string OldStatus { get; init; } = string.Empty;
    public string NewStatus { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
    public int PointsRedeemed { get; init; }
}

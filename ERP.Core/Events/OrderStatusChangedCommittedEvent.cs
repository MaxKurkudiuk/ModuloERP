using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Sales after an order status change commits (Stage 21).
/// <see cref="OrderCommittedEvent"/> fires once at creation; this event covers
/// every later transition (Pending → Paid/Shipped/Cancelled, Paid → Shipped),
/// which is what CRM needs to accrue revenue, points and RFM metrics.
/// Statuses travel as strings so Core does not depend on the Sales enums.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderStatusChangedCommittedEvent : INotification
{
    public int OrderId { get; init; }
    public int? CustomerId { get; init; } // null for legacy orders
    public string OldStatus { get; init; } = string.Empty;
    public string NewStatus { get; init; } = string.Empty;
    public decimal TotalAmount { get; init; }
    public int PointsRedeemed { get; init; }
    public DateTime ChangedAt { get; init; }
}

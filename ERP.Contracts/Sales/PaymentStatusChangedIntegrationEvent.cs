using ERP.Contracts.Common;

namespace ERP.Contracts.Sales;

/// <summary>
/// Published by Sales when <c>Order.PaymentStatus</c> changes (the Finance paid/
/// voided events land through their consumers). New contract from the roadmap
/// catalog — no legacy in-process counterpart. Consumers: Analytics, CRM.
/// Payment statuses travel as strings (the same rationale as the order statuses).
/// OccurredAt = the change moment.
/// </summary>
public sealed record PaymentStatusChangedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int? CustomerId { get; init; } // null for legacy orders
    public string OldPaymentStatus { get; init; } = string.Empty;
    public string NewPaymentStatus { get; init; } = string.Empty;
}

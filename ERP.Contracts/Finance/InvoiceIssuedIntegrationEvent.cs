using ERP.Contracts.Common;

namespace ERP.Contracts.Finance;

/// <summary>
/// Published by Finance when an invoice is issued from a committed order (Stage 19).
/// Consumers: Sales (order ↔ invoice mirror), Analytics. Snapshot subset of the
/// <c>Invoice</c> entity — the immutable totals and customer at the time of issue.
/// OccurredAt = the issuance moment (legacy IssuedAt).
/// </summary>
public sealed record InvoiceIssuedIntegrationEvent : IntegrationEvent
{
    public int InvoiceId { get; init; }
    public string Number { get; init; } = string.Empty; // INV-{yyyy}-{orderId:D6}
    public int OrderId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    public string Currency { get; init; } = "UAH";
    public decimal TotalAmount { get; init; }
}

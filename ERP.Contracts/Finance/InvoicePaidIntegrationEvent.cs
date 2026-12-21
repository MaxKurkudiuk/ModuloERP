using ERP.Contracts.Common;

namespace ERP.Contracts.Finance;

/// <summary>
/// Published by Finance when an invoice is paid. Consumer: Sales — the
/// Order.PaymentStatus sync goes through this event (Stage 31 removes the direct
/// Finance → Sales call); Analytics and CRM receive the outcome indirectly,
/// through the PaymentStatusChangedIntegrationEvent that Sales republishes
/// (roadmap catalog lists Sales, Analytics, CRM). Payload follows the Stage 31
/// plan; its PaidAt maps onto the base OccurredAt. OccurredAt = the payment moment.
/// </summary>
public sealed record InvoicePaidIntegrationEvent : IntegrationEvent
{
    public int InvoiceId { get; init; }
    public int OrderId { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = "UAH";
}

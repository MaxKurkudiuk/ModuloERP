using ERP.Contracts.Common;

namespace ERP.Contracts.Finance;

/// <summary>
/// Published by Finance when an invoice is voided (e.g. a paid order was
/// cancelled). Consumer: Sales — payment-status sync (Stage 31); Analytics and
/// CRM receive the outcome indirectly, through the
/// PaymentStatusChangedIntegrationEvent that Sales republishes (roadmap catalog
/// lists Sales, Analytics, CRM). Payload follows the Stage 31 plan; its VoidedAt
/// maps onto the base OccurredAt. OccurredAt = the void moment.
/// </summary>
public sealed record InvoiceVoidedIntegrationEvent : IntegrationEvent
{
    public int InvoiceId { get; init; }
    public int OrderId { get; init; }
    public string Reason { get; init; } = string.Empty;
}

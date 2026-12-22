using ERP.Contracts.Common;

namespace ERP.Contracts.Core;

/// <summary>
/// Published by Core when a user registers (PendingApproval). Consumed by CRM to
/// create or link the <c>Customer</c> record for the new user. New contract from
/// the roadmap catalog — no legacy in-process counterpart.
/// OccurredAt = the registration moment (legacy RegisteredAt).
/// </summary>
public sealed record CustomerRegisteredIntegrationEvent : IntegrationEvent
{
    public int UserId { get; init; }
    public string Email { get; init; } = string.Empty;
    public string FirstName { get; init; } = string.Empty;
    public string LastName { get; init; } = string.Empty;
}

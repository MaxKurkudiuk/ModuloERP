using ERP.Contracts.Common;

namespace ERP.Contracts.Sales;

/// <summary>
/// Published by Sales when an order is created (draft / awaiting reservation) —
/// integration counterpart of <c>ERP.Core.Events.OrderCreatedEvent</c> (Stage 10).
/// Consumers: Analytics, CRM (roadmap catalog); the reservation saga (Stage 33)
/// will key off it. Sales never references Inventory directly.
/// OccurredAt = the creation moment.
/// </summary>
public sealed record OrderSubmittedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
    public List<OrderLineSnapshot> Items { get; init; } = new();
}

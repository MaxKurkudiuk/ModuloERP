using ERP.Contracts.Common;

namespace ERP.Contracts.Core;

/// <summary>
/// Published by the catalog (Core) when an item is created or updated —
/// integration counterpart of <c>ERP.Core.Events.ItemChangedEvent</c> (Stage 22).
/// Consumers: Inventory, Sales, Analytics (roadmap catalog). Analytics refreshes
/// the item read model; the catalog write has already committed, so consumers
/// must never throw back into the request. OccurredAt = the change moment.
/// </summary>
public sealed record ItemChangedIntegrationEvent : IntegrationEvent
{
    public int ItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal BasePrice { get; init; }
    public ItemChangeType ChangeType { get; init; }
}

public enum ItemChangeType
{
    Created,
    Updated,
}

using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory after a warehouse is created, updated or deleted —
/// integration counterpart of <c>ERP.Core.Events.WarehouseChangedEvent</c>
/// (Stage 22). Consumer: Analytics (warehouse read model and the denormalized
/// warehouse names in the stock projections). Published only after the Inventory
/// write commits. OccurredAt = the change moment.
/// </summary>
public sealed record WarehouseChangedIntegrationEvent : IntegrationEvent
{
    public int WarehouseId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public WarehouseChangeType ChangeType { get; init; }
}

public enum WarehouseChangeType
{
    Created,
    Updated,
    Deleted,
}

using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory after a stock level for a (warehouse, item) pair is
/// adjusted or transferred — integration counterpart of
/// <c>ERP.Core.Events.StockLevelChangedEvent</c> (Stage 22). Since Stage 31
/// Крок 3 it also carries the absolute post-change <see cref="Quantity"/>, so
/// Analytics projects the read model from the payload alone (no source re-read).
/// A <c>null</c> quantity means a pre-Крок-3 journal row whose payload is
/// insufficient — consumers must skip the projection rather than apply a wrong
/// absolute value. Consumer: Analytics (the only consumer — verified at
/// Stage 32 Крок 4; Purchasing reads live stock through the IInventoryReader
/// read contract, never through this event).
/// OccurredAt = the adjustment moment.
/// </summary>
public sealed record StockLevelChangedIntegrationEvent : IntegrationEvent
{
    public int WarehouseId { get; init; }
    public int ItemId { get; init; }

    /// <summary>
    /// Absolute quantity on the warehouse after the change. Nullable for
    /// backward compatibility: journal rows published before Stage 31 Крок 3
    /// deserialize to null and must not be projected as a quantity.
    /// </summary>
    public int? Quantity { get; init; }
}

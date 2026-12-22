using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory after a stock level for a (warehouse, item) pair is
/// adjusted or transferred — integration counterpart of
/// <c>ERP.Core.Events.StockLevelChangedEvent</c> (Stage 22). Carries only the
/// key: Analytics re-reads the current source row, so a replayed event can never
/// resurrect an old quantity. Consumers: Analytics, Purchasing.
/// OccurredAt = the adjustment moment.
/// </summary>
public sealed record StockLevelChangedIntegrationEvent : IntegrationEvent
{
    public int WarehouseId { get; init; }
    public int ItemId { get; init; }
}

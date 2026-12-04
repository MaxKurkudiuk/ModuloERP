using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Inventory after a stock level for a (warehouse, item) pair is
/// adjusted or transferred (Stage 22). Carries only the key — Analytics re-reads
/// the current source row, so a replayed event can never resurrect an old
/// quantity. Published only after commit; consumers must never throw back into
/// the request.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record StockLevelChangedEvent : INotification
{
    public int WarehouseId { get; init; }
    public int ItemId { get; init; }
    public DateTime OccurredAt { get; init; }
}

using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Inventory after a stock level for a (warehouse, item) pair is
/// adjusted or transferred (Stage 22). Since Stage 31 Крок 3 it also carries the
/// absolute post-change <see cref="Quantity"/> (the legacy shape is produced by
/// the integration-event bridge), so Analytics projects from the payload alone;
/// a null quantity means a pre-Крок-3 event whose payload is insufficient and
/// must not be projected. Published only after commit; consumers must never
/// throw back into the request.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record StockLevelChangedEvent : INotification
{
    public int WarehouseId { get; init; }
    public int ItemId { get; init; }

    /// <summary>Absolute quantity after the change; null = unknown (legacy row).</summary>
    public int? Quantity { get; init; }

    public DateTime OccurredAt { get; init; }
}

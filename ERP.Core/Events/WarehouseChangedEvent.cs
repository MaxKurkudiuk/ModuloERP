using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Inventory after a warehouse is created, updated or deleted
/// (Stage 22). Analytics uses it to refresh the <c>WarehouseReadModel</c> and the
/// denormalized warehouse names in the stock projections. Published only after
/// the Inventory write commits; consumers must never throw back into the request.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record WarehouseChangedEvent : INotification
{
    public int WarehouseId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Location { get; init; } = string.Empty;
    public WarehouseChangeType ChangeType { get; init; }
    public DateTime OccurredAt { get; init; }
}

public enum WarehouseChangeType
{
    Created,
    Updated,
    Deleted,
}

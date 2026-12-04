using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by the catalog after an item is created or updated (Stage 22).
/// Analytics uses it to refresh the <c>ItemReadModel</c>; the catalog write has
/// already committed, so consumers must never throw back into the request.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record ItemChangedEvent : INotification
{
    public int ItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public decimal BasePrice { get; init; }
    public ItemChangeType ChangeType { get; init; }
    public DateTime OccurredAt { get; init; }
}

public enum ItemChangeType
{
    Created,
    Updated,
}

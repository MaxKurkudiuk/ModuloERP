using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Sales when an order is cancelled and the transaction commits.
/// Mirrors <see cref="OrderCancelledEvent"/> but fires post-commit, so a rolled-back
/// cancellation never produces a premature invoice closure. Consumed by Finance.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderCancelledCommittedEvent : INotification
{
    public int OrderId { get; init; }
    public bool WasPaid { get; init; }
    public decimal TotalAmount { get; init; }
    public DateTime CancelledAt { get; init; }
}

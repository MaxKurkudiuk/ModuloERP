using ERP.Contracts.Common;

namespace ERP.Contracts.Sales;

/// <summary>
/// Published by Sales when a cancellation commits — the integration counterpart
/// merging the legacy <c>OrderCancelledEvent</c> (in-transaction, Inventory stock
/// return) and <c>OrderCancelledCommittedEvent</c> (post-commit, Finance closure)
/// into one post-commit fact. Consumers: Inventory (stock back), Finance (invoice
/// void / refund), Analytics, CRM. A cancelled Paid order additionally needs a
/// money refund (flagged via <see cref="WasPaid"/>).
/// OccurredAt = the cancellation moment (legacy CancelledAt).
/// </summary>
public sealed record OrderCancelledIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
    public bool WasPaid { get; init; }
    public decimal TotalAmount { get; init; }
    public List<OrderLineSnapshot> Items { get; init; } = new();
}

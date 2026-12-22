namespace ERP.Modules.CRM.Services;

/// <summary>
/// Applies Sales order lifecycle events to the CRM projection (Stage 30 Крок 5).
/// Shared by the legacy MediatR handlers and the integration consumers, so both
/// event paths keep one implementation.
/// <para>
/// Idempotency: the projection row is keyed by <c>OrderId</c> (EnsureAsync) and
/// the loyalty ledger by <c>(OrderId, Type)</c>, so a replayed event is a no-op.
/// Legacy orders (CustomerId null or &lt;= 0) are skipped everywhere.
/// </para>
/// <para>
/// Failures propagate to the caller: the handlers and consumers log a warning
/// and rely on reconcile (POST customers reconcile) to repair a missing row.
/// </para>
/// </summary>
public interface IOrderEventService
{
    /// <summary>
    /// Projects a freshly committed order: creates the CustomerOrder row,
    /// reserves the points the customer spent (clamped to the balance) and
    /// recalculates metrics, all in one CRM transaction.
    /// </summary>
    Task ApplyCommittedAsync(
        int orderId,
        int? customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime occurredAt,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies a committed status change to the projection: transitions are
    /// applied against the projection's stored status, Pending → Paid/Shipped
    /// earns points once and stamps RevenueAt, Cancelled restores reserved
    /// points and reverses awarded ones. Unknown statuses are logged and skipped.
    /// </summary>
    Task ApplyStatusChangedAsync(
        int orderId,
        int? customerId,
        string newStatus,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime occurredAt,
        CancellationToken cancellationToken = default);
}

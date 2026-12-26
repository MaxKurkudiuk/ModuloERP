namespace ERP.Modules.Inventory.Services;

/// <summary>
/// Post-commit fact cascade for order-driven stock changes (Stage 31 Крок 3).
/// <para>
/// The order handlers run inside the Sales transaction (decision D1: the
/// journal write is not part of that transaction — a rollback would leave
/// phantom rows), so they cannot journal the Analytics facts themselves. The
/// post-commit <c>OrderCommitted</c> / <c>OrderCancelledCommitted</c> facts
/// trigger the publication here instead: the movement rows the in-transaction
/// handler journaled (looked up by their deterministic Reference) plus the
/// absolute stock level of every touched pair.
/// </para>
/// <para>
/// Idempotent by construction: movement facts are keyed by MovementId and
/// levels are absolutes, so the Dual double-delivery (handler + consumer) and
/// redeliveries are harmless.
/// </para>
/// </summary>
public interface IOrderStockFactsPublisher
{
    /// <summary>
    /// Publishes the "ORDER-{orderId}" Outbound journal rows + absolute levels
    /// for the order's items (order-deduction cascade).
    /// </summary>
    Task PublishOrderDeductionFactsAsync(
        int orderId,
        int warehouseId,
        IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes the "ORD-{orderId}" return journal rows + absolute levels for
    /// the returned items (cancellation cascade).
    /// </summary>
    Task PublishCancellationFactsAsync(
        int orderId,
        int warehouseId,
        IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken = default);
}

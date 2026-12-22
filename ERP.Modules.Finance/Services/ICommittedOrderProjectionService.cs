namespace ERP.Modules.Finance.Services;

/// <summary>
/// One line of the committed-order projection (Stage 31 Крок 2). Mirrors
/// <see cref="InvoiceCreationLine"/> and the integration <c>OrderLineSnapshot</c>:
/// the immutable catalog snapshot carried by the commit event.
/// </summary>
public sealed record CommittedOrderProjectionLine(
    int ItemId,
    string Code,
    string Name,
    int Quantity,
    decimal UnitPrice);

/// <summary>
/// Committed-order header payload for <see cref="ICommittedOrderProjectionService"/>
/// (Stage 31 Крок 2): the fields both the legacy MediatR handler and the
/// integration consumer fill from their event. <see cref="CommittedAt"/> is the
/// legacy CreatedAt on the handler path and the event OccurredAt (the commit
/// moment) on the consumer path — the same mapping the invoice creation uses
/// for IssuedAt.
/// </summary>
public sealed record CommittedOrderProjectionData
{
    public int OrderId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    // Legacy serialized { name, phone } snapshot — kept verbatim on the
    // projection so /sync recreates the invoice's CustomerInfo unchanged.
    public string CustomerInfo { get; init; } = string.Empty;
    public decimal Subtotal { get; init; }
    public decimal TotalAmount { get; init; }
    public DateTime CommittedAt { get; init; }
    public IReadOnlyList<CommittedOrderProjectionLine> Lines { get; init; } = [];
}

/// <summary>
/// Records Finance's local projection of a committed sales order (Stage 31
/// Крок 2, ADR 0003). Shared by the legacy MediatR handler and the integration
/// consumer, so both event paths keep one implementation.
/// <para>
/// Idempotency key: <c>CommittedOrders.OrderId</c> (the event's natural key) —
/// a redelivered event carries the identical immutable snapshot and is a
/// logged no-op. Unlike invoice creation, a projection failure propagates:
/// the projection is the /sync repair source and the fiscal data source, so
/// losing it silently would strand the order (the Stage 23 outbox / MassTransit
/// retry is the recovery path).
/// </para>
/// </summary>
public interface ICommittedOrderProjectionService
{
    /// <summary>
    /// Writes the projection header and its lines in one transaction: a crash
    /// between the two SaveChanges must not leave a projection without lines
    /// (the replay above would then skip it and /sync would recreate an
    /// item-less invoice).
    /// </summary>
    Task RecordAsync(CommittedOrderProjectionData data, CancellationToken cancellationToken = default);
}
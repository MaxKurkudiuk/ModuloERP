namespace ERP.Modules.Finance.Services;

/// <summary>
/// One invoice line for the creation service (Stage 30 Крок 5). Mirrors the legacy
/// <c>OrderInvoiceItem</c> and the integration <c>OrderLineSnapshot</c>: the
/// consumer never needs to re-join the catalog.
/// </summary>
public sealed record InvoiceCreationLine(
    int ItemId,
    string Code,
    string Name,
    int Quantity,
    decimal UnitPrice);

/// <summary>
/// Invoice header payload for <see cref="IInvoiceCreationService"/> (Stage 30 Крок 5):
/// the fields both the legacy MediatR handler and the integration consumer fill
/// from their event. <see cref="IssuedAt"/> is the legacy CreatedAt on the handler
/// path and the event OccurredAt (the commit moment) on the consumer path.
/// </summary>
public sealed record InvoiceCreationData
{
    public int OrderId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    // Legacy serialized { name, phone } snapshot — kept on the invoice for Finance.
    public string CustomerInfo { get; init; } = string.Empty;
    public decimal Subtotal { get; init; }
    public decimal TotalAmount { get; init; }
    public DateTime IssuedAt { get; init; }
    public IReadOnlyList<InvoiceCreationLine> Items { get; init; } = [];
}

/// <summary>
/// Creates the invoice for a committed sales order (Stage 30 Крок 5). Shared by
/// the legacy MediatR handler and the integration consumer, so both event paths
/// keep one implementation.
/// <para>
/// Idempotency key: <c>Invoices.OrderId</c> — an existing invoice for the order
/// makes the call a logged no-op, so a redelivered event never duplicates the
/// document. Failures propagate to the caller: the handler and the consumer both
/// log a warning and rely on POST /api/finance/invoices/sync as the repair path.
/// </para>
/// </summary>
public interface IInvoiceCreationService
{
    /// <summary>
    /// Writes the invoice header and its lines in one transaction: a crash
    /// between the two SaveChanges must not leave an invoice without items
    /// (the exists-check above would then skip the repair).
    /// </summary>
    Task CreateForOrderAsync(InvoiceCreationData data, CancellationToken cancellationToken = default);
}

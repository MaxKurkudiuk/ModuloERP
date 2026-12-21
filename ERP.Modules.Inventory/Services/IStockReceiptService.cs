namespace ERP.Modules.Inventory.Services;

/// <summary>
/// One received purchase-order line that Inventory posts to stock (Stage 30 Крок 5).
/// Mirrors the legacy <c>PurchaseOrderReceivedItem</c> and the integration snapshot:
/// the stock write only needs the quantity.
/// </summary>
public sealed record StockReceiptLine(int ItemId, int Quantity);

/// <summary>
/// Posts inbound stock for a received purchase order (Stage 30 Крок 5). Shared by
/// the legacy MediatR handler and the integration consumer, so both event paths
/// keep one implementation.
/// <para>
/// Idempotent per document: a movement with Reference "PO-{id}" means the receipt
/// was already posted, so a repeated event (or /repost) is a no-op; the unique
/// (Reference, ItemId) index is the race guard for simultaneous deliveries.
/// </para>
/// </summary>
public interface IStockReceiptService
{
    /// <summary>
    /// Increments the stock for every line and writes the inbound journal rows in
    /// one SaveChanges: either the whole document posts or none.
    /// </summary>
    Task PostReceivedAsync(
        int purchaseOrderId,
        int warehouseId,
        string receivedBy,
        IReadOnlyList<StockReceiptLine> items,
        CancellationToken cancellationToken = default);
}

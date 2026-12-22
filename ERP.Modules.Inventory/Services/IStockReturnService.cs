namespace ERP.Modules.Inventory.Services;

/// <summary>
/// One line of a cancelled order to return to stock (Stage 30 Крок 5). Mirrors the
/// legacy <c>OrderStockItem</c> and the integration <c>OrderLineSnapshot</c>: the
/// stock write only needs the item and the quantity.
/// </summary>
public sealed record StockReturnLine(int ItemId, int Quantity);

/// <summary>
/// Returns the items of a cancelled order to the warehouse (Stage 30 Крок 5).
/// Shared by the legacy MediatR handler and the integration consumer, so both
/// event paths keep one implementation.
/// <para>
/// Idempotent per order: the inbound movements carry Reference "ORD-{orderId}",
/// so a redelivered cancellation event is a no-op; the unique (Reference, ItemId)
/// index is the race guard for simultaneous deliveries. Lines sharing an item are
/// merged into one movement per item — the index allows one movement per item per
/// referenced document, and a cancelled order is posted as one document.
/// </para>
/// <para>
/// A missing warehouse throws <see cref="KeyNotFoundException"/>: the legacy
/// in-transaction path lets it abort the Sales cancellation (404), while the
/// consumer path lets MassTransit retry and eventually dead-letter (approved
/// Крок 5 deviation — post-commit consumers cannot roll Sales back).
/// </para>
/// </summary>
public interface IStockReturnService
{
    /// <summary>
    /// Restores (or recreates) the stock rows and writes the inbound journal rows
    /// in one SaveChanges: stock and journal commit together.
    /// </summary>
    Task ReturnOrderStockAsync(
        int orderId,
        int warehouseId,
        IReadOnlyList<StockReturnLine> items,
        CancellationToken cancellationToken = default);
}

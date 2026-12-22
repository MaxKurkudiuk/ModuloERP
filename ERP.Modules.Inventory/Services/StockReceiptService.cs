using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

/// <inheritdoc cref="IStockReceiptService"/>
/// <remarks>
/// Moved verbatim from the legacy PurchaseOrderReceivedEventHandler (Stage 30 Крок 5):
/// the handler now delegates here, and the integration consumer calls the same code.
/// Stage 31 Крок 3: after a real post the service also journals the stock-level and
/// movement facts (decision D1) — both callers run after the purchase-order commit,
/// so publishing here is safe; the no-op path publishes nothing.
/// </remarks>
public class StockReceiptService(
    InventoryDbContext inventoryContext,
    IStockFactPublisher stockFacts) : IStockReceiptService
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;
    private readonly IStockFactPublisher _stockFacts = stockFacts;

    public async Task PostReceivedAsync(
        int purchaseOrderId,
        int warehouseId,
        string receivedBy,
        IReadOnlyList<StockReceiptLine> items,
        CancellationToken cancellationToken = default)
    {
        var reference = $"PO-{purchaseOrderId}";

        var alreadyPosted = await _inventoryContext.StockMovements
            .AnyAsync(m => m.Reference == reference, cancellationToken);
        if (alreadyPosted)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var createdBy = string.IsNullOrWhiteSpace(receivedBy)
            ? "system"
            : receivedBy.Trim();

        var movements = new List<StockMovement>(items.Count);
        var levels = new List<(int ItemId, int Quantity)>(items.Count);

        foreach (var item in items)
        {
            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == warehouseId && s.ItemId == item.ItemId,
                    cancellationToken);

            if (stock is null)
            {
                stock = new Stock
                {
                    WarehouseId = warehouseId,
                    ItemId = item.ItemId,
                    Quantity = item.Quantity,
                    UpdatedAt = now,
                };
                _inventoryContext.Stocks.Add(stock);
            }
            else
            {
                stock.Quantity += item.Quantity;
                stock.UpdatedAt = now;
            }

            var movement = new StockMovement
            {
                SourceWarehouseId = warehouseId,
                TargetWarehouseId = null,
                ItemId = item.ItemId,
                Type = StockMovementType.Inbound,
                Quantity = item.Quantity,
                Reference = reference,
                CreatedBy = createdBy,
                CreatedAt = now,
            };
            _inventoryContext.StockMovements.Add(movement);
            movements.Add(movement);

            // The absolute post-change level, published after the commit below.
            levels.Add((item.ItemId, stock.Quantity));
        }

        // One SaveChanges = one transaction: stock and journal commit together.
        await _inventoryContext.SaveChangesAsync(cancellationToken);

        // Stage 31 Крок 3 (decision D1): the facts go out only after the stock
        // and journal rows committed — the movement Ids exist by then, and a
        // failed publish never turns the posted receipt into an error.
        foreach (var (itemId, quantity) in levels)
        {
            await _stockFacts.PublishStockLevelChangedAsync(
                warehouseId, itemId, quantity, cancellationToken);
        }

        foreach (var movement in movements)
        {
            await _stockFacts.PublishStockMovementRecordedAsync(movement, cancellationToken);
        }
    }
}

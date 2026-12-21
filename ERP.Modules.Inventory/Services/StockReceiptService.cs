using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

/// <inheritdoc cref="IStockReceiptService"/>
/// <remarks>
/// Moved verbatim from the legacy PurchaseOrderReceivedEventHandler (Stage 30 Крок 5):
/// the handler now delegates here, and the integration consumer calls the same code.
/// </remarks>
public class StockReceiptService(InventoryDbContext inventoryContext) : IStockReceiptService
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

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

            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = warehouseId,
                TargetWarehouseId = null,
                ItemId = item.ItemId,
                Type = StockMovementType.Inbound,
                Quantity = item.Quantity,
                Reference = reference,
                CreatedBy = createdBy,
                CreatedAt = now,
            });
        }

        // One SaveChanges = one transaction: stock and journal commit together.
        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}

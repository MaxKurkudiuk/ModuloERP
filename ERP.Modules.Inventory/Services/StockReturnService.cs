using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

/// <inheritdoc cref="IStockReturnService"/>
/// <remarks>
/// Moved from the legacy OrderCancelledEventHandler (Stage 30 Крок 5) with one
/// addition: the inbound movements now carry Reference "ORD-{orderId}" and the
/// service checks it first, which is what makes the post-commit consumer path
/// idempotent (the legacy in-transaction path relied on the Sales rollback
/// instead). Duplicate item lines are merged per item — see the interface doc.
/// </remarks>
public class StockReturnService(InventoryDbContext inventoryContext) : IStockReturnService
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

    public async Task ReturnOrderStockAsync(
        int orderId,
        int warehouseId,
        IReadOnlyList<StockReturnLine> items,
        CancellationToken cancellationToken = default)
    {
        // Idempotency first: a cancellation is posted once per order, even if the
        // warehouse was deleted meanwhile (the stock is already back).
        var reference = $"ORD-{orderId}";
        var alreadyPosted = await _inventoryContext.StockMovements
            .AnyAsync(m => m.Reference == reference, cancellationToken);
        if (alreadyPosted)
        {
            return;
        }

        var warehouseExists = await _inventoryContext.Warehouses
            .AnyAsync(w => w.Id == warehouseId, cancellationToken);
        if (!warehouseExists)
        {
            throw new KeyNotFoundException($"Склад з Id={warehouseId} не знайдено.");
        }

        var now = DateTime.UtcNow;
        var createdBy = $"Замовлення #{orderId}";

        foreach (var group in items.GroupBy(i => i.ItemId))
        {
            var quantity = group.Sum(i => i.Quantity);

            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == warehouseId && s.ItemId == group.Key,
                    cancellationToken);

            if (stock is null)
            {
                // A cancelled sale must not depend on stock rows deleted meanwhile.
                _inventoryContext.Stocks.Add(new Stock
                {
                    WarehouseId = warehouseId,
                    ItemId = group.Key,
                    Quantity = quantity,
                    UpdatedAt = now,
                });
            }
            else
            {
                stock.Quantity += quantity;
                stock.UpdatedAt = now;
            }

            // Журнал (Stage 15.2): той же SaveChanges — повернення і лог компустяться разом.
            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = warehouseId,
                TargetWarehouseId = null,
                ItemId = group.Key,
                Type = StockMovementType.Inbound,
                Quantity = quantity,
                Reference = reference,
                CreatedBy = createdBy,
                CreatedAt = now,
            });
        }

        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}

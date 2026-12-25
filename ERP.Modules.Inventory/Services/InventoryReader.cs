using ERP.Contracts.Inventory;
using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

/// <summary>
/// In-process <see cref="IInventoryReader"/> over <c>inventory."Warehouses"</c>
/// and <c>inventory."Stocks"</c> (Stage 31 Крок 4). Read-only: Purchasing
/// never writes to Inventory. When Inventory becomes a separate service
/// (Stage 32/34) the DI registration in <c>InventoryExtension</c> swaps this
/// class for an HTTP client — consumer code never changes. Registered scoped
/// (the DbContext is scoped).
/// </summary>
public class InventoryReader(InventoryDbContext inventoryDb) : IInventoryReader
{
    public async Task<IReadOnlyList<WarehouseSnapshot>> GetWarehousesAsync(
        IEnumerable<int> warehouseIds, CancellationToken cancellationToken = default)
    {
        var ids = warehouseIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => ids.Contains(w.Id))
            .Select(w => new WarehouseSnapshot(w.Id, w.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<StockSnapshot>> GetStockAsync(
        IEnumerable<int> warehouseIds, IEnumerable<int> itemIds,
        CancellationToken cancellationToken = default)
    {
        var warehouseIdsList = warehouseIds.Distinct().ToList();
        var itemIdsList = itemIds.Distinct().ToList();
        if (warehouseIdsList.Count == 0 || itemIdsList.Count == 0)
        {
            return [];
        }

        return await inventoryDb.Stocks
            .AsNoTracking()
            .Where(s => warehouseIdsList.Contains(s.WarehouseId)
                        && itemIdsList.Contains(s.ItemId))
            .Select(s => new StockSnapshot(s.WarehouseId, s.ItemId, s.Quantity))
            .ToListAsync(cancellationToken);
    }
}
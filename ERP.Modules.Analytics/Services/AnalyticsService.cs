using ERP.Core.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Services;

// Read-only KPIs across the three bounded contexts (no writes, no transactions).
public class AnalyticsService(
    CoreDbContext coreDb,
    InventoryDbContext inventoryDb,
    SalesDbContext salesDb) : IAnalyticsService
{
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly SalesDbContext _salesDb = salesDb;

    public async Task<AnalyticsSummaryDto> GetSummaryAsync()
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        return new AnalyticsSummaryDto
        {
            ItemsCount = await _coreDb.Items.CountAsync(),
            WarehousesCount = await _inventoryDb.Warehouses.CountAsync(),
            ActiveOrdersThisMonth = await _salesDb.Orders.CountAsync(o =>
                o.Status != OrderStatus.Cancelled && o.CreatedAt >= monthStart),
        };
    }

    // Operational warnings: thinnest stocks first. Names are joined from the
    // Inventory and Core contexts — same read-join pattern as stocks/movements.
    public async Task<IReadOnlyList<LowStockItemDto>> GetLowStockAsync(int threshold)
    {
        var rows = await _inventoryDb.Stocks
            .AsNoTracking()
            .Where(s => s.Quantity <= threshold)
            .OrderBy(s => s.Quantity)
            .ThenBy(s => s.Id)
            .ToListAsync();

        var warehouseIds = rows.Select(s => s.WarehouseId).Distinct().ToList();
        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id);

        var itemIds = rows.Select(s => s.ItemId).Distinct().ToList();
        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        return rows.Select(s =>
        {
            warehouses.TryGetValue(s.WarehouseId, out var warehouse);
            items.TryGetValue(s.ItemId, out var item);
            return new LowStockItemDto
            {
                ItemId = s.ItemId,
                ItemCode = item?.Code ?? "—",
                ItemName = item?.Name ?? "—",
                WarehouseId = s.WarehouseId,
                WarehouseName = warehouse?.Name ?? "—",
                Quantity = s.Quantity,
            };
        }).ToList();
    }
}

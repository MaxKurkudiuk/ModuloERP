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
}

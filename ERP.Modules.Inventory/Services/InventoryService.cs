using ERP.Core.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

public class InventoryService(InventoryDbContext inventoryDb, CoreDbContext coreDb) : IInventoryService
{
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly CoreDbContext _coreDb = coreDb;

    public async Task<IReadOnlyList<StockDto>> GetStocksByWarehouseAsync(int warehouseId)
    {
        var warehouse = await _inventoryDb.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == warehouseId)
            ?? throw new KeyNotFoundException($"Склад з Id={warehouseId} не знайдено.");
        var stocks = await _inventoryDb.Stocks
            .AsNoTracking()
            .Where(s => s.WarehouseId == warehouseId)
            .ToListAsync();

        var itemIds = stocks.Select(s => s.ItemId).Distinct().ToList();

        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        return stocks.Select(s =>
        {
            items.TryGetValue(s.ItemId, out var item);
            return new StockDto
            {
                Id = s.Id,
                WarehouseName = warehouse.Name,
                ItemId = s.ItemId,
                ItemName = item?.Name ?? "—",
                ItemCode = item?.Code ?? "—",
                Quantity = s.Quantity,
            };
        }).ToList();
    }

    public async Task<StockDto> AdjustStockAsync(AdjustStockDto dto)
    {
        var warehouse = await _inventoryDb.Warehouses
            .FirstOrDefaultAsync(w => w.Id == dto.WarehouseId)
            ?? throw new KeyNotFoundException($"Склад з Id={dto.WarehouseId} не знайдено.");
        var stock = await _inventoryDb.Stocks
            .FirstOrDefaultAsync(s => s.WarehouseId == dto.WarehouseId && s.ItemId == dto.ItemId);

        if (stock is null)
        {
            if (dto.Quantity < 0)
            {
                throw new InvalidOperationException("Недостатньо товару на складі.");
            }

            stock = new Stock
            {
                WarehouseId = dto.WarehouseId,
                ItemId = dto.ItemId,
                Quantity = dto.Quantity,
                UpdatedAt = DateTime.UtcNow,
            };
            _inventoryDb.Stocks.Add(stock);
        }
        else
        {
            var newQuantity = stock.Quantity + dto.Quantity;
            if (newQuantity < 0)
            {
                throw new InvalidOperationException("Недостатньо товару на складі.");
            }

            stock.Quantity = newQuantity;
            stock.UpdatedAt = DateTime.UtcNow;
        }

        await _inventoryDb.SaveChangesAsync();

        var item = await _coreDb.Items
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == stock.ItemId);

        return new StockDto
        {
            Id = stock.Id,
            WarehouseName = warehouse.Name,
            ItemId = stock.ItemId,
            ItemName = item?.Name ?? "—",
            ItemCode = item?.Code ?? "—",
            Quantity = stock.Quantity,
        };
    }
}

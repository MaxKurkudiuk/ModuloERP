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

    public async Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync() 
        => await _inventoryDb.Warehouses
            .AsNoTracking()
            .OrderBy(w => w.Id)
            .Select(w => new WarehouseDto
            {
                Id = w.Id,
                Name = w.Name,
                Location = w.Location,
            })
            .ToListAsync();

    public async Task<WarehouseDto> GetWarehouseAsync(int id)
    {
        var warehouse = await _inventoryDb.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id)
            ?? throw new KeyNotFoundException($"Склад з Id={id} не знайдено.");
        return ToDto(warehouse);
    }

    public async Task<WarehouseDto> CreateWarehouseAsync(Warehouse warehouse)
    {
        await EnsureNameUniqueAsync(warehouse.Name.Trim(), null);
        _inventoryDb.Warehouses.Add(warehouse);
        await _inventoryDb.SaveChangesAsync();
        return ToDto(warehouse);
    }

    public async Task<WarehouseDto> UpdateWarehouseAsync(int id, UpdateWarehouseDto dto)
    {
        var warehouse = await _inventoryDb.Warehouses
            .FirstOrDefaultAsync(w => w.Id == id)
            ?? throw new KeyNotFoundException($"Склад з Id={id} не знайдено.");

        var name = dto.Name.Trim();
        await EnsureNameUniqueAsync(name, id);

        warehouse.Name = name;
        warehouse.Location = dto.Location.Trim();
        await _inventoryDb.SaveChangesAsync();
        return ToDto(warehouse);
    }

    public async Task DeleteWarehouseAsync(int id)
    {
        var warehouse = await _inventoryDb.Warehouses
            .FirstOrDefaultAsync(w => w.Id == id)
            ?? throw new KeyNotFoundException($"Склад з Id={id} не знайдено.");

        var hasStock = await _inventoryDb.Stocks
            .AnyAsync(s => s.WarehouseId == id && s.Quantity > 0);
        if (hasStock)
        {
            throw new InvalidOperationException("Неможливо видалити склад, на якому є товари.");
        }

        _inventoryDb.Warehouses.Remove(warehouse);
        await _inventoryDb.SaveChangesAsync();
    }

    private async Task EnsureNameUniqueAsync(string name, int? excludeId)
    {
        var exists = await _inventoryDb.Warehouses
            .AnyAsync(w => w.Id != excludeId && w.Name.ToLower() == name.ToLower());
        if (exists)
        {
            throw new InvalidOperationException($"Склад з назвою '{name}' вже існує.");
        }
    }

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

    public async Task<StockDto> AdjustStockAsync(AdjustStockDto dto, string createdBy)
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

        // Journal (Stage 15.2): the movement shares this SaveChanges, so stock
        // and log commit atomically. Sign decides the type: receive vs write-off.
        _inventoryDb.StockMovements.Add(new StockMovement
        {
            SourceWarehouseId = dto.WarehouseId,
            TargetWarehouseId = null,
            ItemId = dto.ItemId,
            Type = dto.Quantity >= 0 ? StockMovementType.Inbound : StockMovementType.Outbound,
            Quantity = Math.Abs(dto.Quantity),
            CreatedBy = NormalizeActor(createdBy),
            CreatedAt = DateTime.UtcNow,
        });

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

    // Atomic warehouse-to-warehouse move: both legs commit together, so a
    // failure can never lose units between two separate adjust calls.
    public async Task<StockDto> TransferStockAsync(TransferStockDto dto, string createdBy)
    {
        var fromWarehouse = await _inventoryDb.Warehouses
            .FirstOrDefaultAsync(w => w.Id == dto.FromWarehouseId)
            ?? throw new KeyNotFoundException($"Склад з Id={dto.FromWarehouseId} не знайдено.");
        var toExists = await _inventoryDb.Warehouses
            .AnyAsync(w => w.Id == dto.ToWarehouseId);
        if (!toExists)
        {
            throw new KeyNotFoundException($"Склад з Id={dto.ToWarehouseId} не знайдено.");
        }

        await using var transaction = await _inventoryDb.Database.BeginTransactionAsync();
        try
        {
            var source = await _inventoryDb.Stocks
                .FirstOrDefaultAsync(s => s.WarehouseId == dto.FromWarehouseId && s.ItemId == dto.ItemId);
            if (source is null || source.Quantity < dto.Quantity)
            {
                throw new InvalidOperationException("Недостатньо товару на складі для переміщення.");
            }
            source.Quantity -= dto.Quantity;
            source.UpdatedAt = DateTime.UtcNow;

            var target = await _inventoryDb.Stocks
                .FirstOrDefaultAsync(s => s.WarehouseId == dto.ToWarehouseId && s.ItemId == dto.ItemId);
            if (target is null)
            {
                target = new Stock
                {
                    WarehouseId = dto.ToWarehouseId,
                    ItemId = dto.ItemId,
                    Quantity = dto.Quantity,
                    UpdatedAt = DateTime.UtcNow,
                };
                _inventoryDb.Stocks.Add(target);
            }
            else
            {
                target.Quantity += dto.Quantity;
                target.UpdatedAt = DateTime.UtcNow;
            }

            // Journal (Stage 15.2): one Transfer row per move, inside the same
            // transaction — a rollback wipes the log together with the legs.
            _inventoryDb.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = dto.FromWarehouseId,
                TargetWarehouseId = dto.ToWarehouseId,
                ItemId = dto.ItemId,
                Type = StockMovementType.Transfer,
                Quantity = dto.Quantity,
                CreatedBy = NormalizeActor(createdBy),
                CreatedAt = DateTime.UtcNow,
            });

            await _inventoryDb.SaveChangesAsync();
            await transaction.CommitAsync();

            var item = await _coreDb.Items
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.Id == dto.ItemId);

            return new StockDto
            {
                Id = source.Id,
                WarehouseName = fromWarehouse.Name,
                ItemId = source.ItemId,
                ItemName = item?.Name ?? "—",
                ItemCode = item?.Code ?? "—",
                Quantity = source.Quantity,
            };
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private static WarehouseDto ToDto(Warehouse warehouse) => new()
    {
        Id = warehouse.Id,
        Name = warehouse.Name,
        Location = warehouse.Location,
    };

    private static string NormalizeActor(string createdBy)
        => string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim();
}

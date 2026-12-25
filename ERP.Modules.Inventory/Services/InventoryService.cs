using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Inventory.Services;

public class InventoryService(
    InventoryDbContext inventoryDb,
    ICatalogReader catalog,
    IEventPublisher publisher,
    IStockFactPublisher stockFacts,
    ILogger<InventoryService> logger) : IInventoryService
{
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly ICatalogReader _catalog = catalog;
    private readonly IEventPublisher _publisher = publisher;
    private readonly IStockFactPublisher _stockFacts = stockFacts;
    private readonly ILogger<InventoryService> _logger = logger;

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
        await PublishWarehouseChangedAsync(warehouse, WarehouseChangeType.Created);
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
        await PublishWarehouseChangedAsync(warehouse, WarehouseChangeType.Updated);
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
        // The entity still carries the pre-delete snapshot, which is exactly what
        // the read model needs to remove the row and its denormalized names.
        await PublishWarehouseChangedAsync(warehouse, WarehouseChangeType.Deleted);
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
        var movement = new StockMovement
        {
            SourceWarehouseId = dto.WarehouseId,
            TargetWarehouseId = null,
            ItemId = dto.ItemId,
            Type = dto.Quantity >= 0 ? StockMovementType.Inbound : StockMovementType.Outbound,
            Quantity = Math.Abs(dto.Quantity),
            CreatedBy = NormalizeActor(createdBy),
            CreatedAt = DateTime.UtcNow,
        };
        _inventoryDb.StockMovements.Add(movement);

        await _inventoryDb.SaveChangesAsync();

        // Stage 31 Крок 3 (decision D1): post-commit facts — the absolute
        // quantity travels with the event, and the journal row is published as
        // a StockMovementRecorded fact for the movements projection.
        await _stockFacts.PublishStockLevelChangedAsync(dto.WarehouseId, dto.ItemId, stock.Quantity);
        await _stockFacts.PublishStockMovementRecordedAsync(movement);

        // Stage 31 Крок 4: catalog display data through the read contract —
        // a missing item degrades to "—" exactly as the direct query did.
        var item = await _catalog.GetItemAsync(stock.ItemId);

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
            var movement = new StockMovement
            {
                SourceWarehouseId = dto.FromWarehouseId,
                TargetWarehouseId = dto.ToWarehouseId,
                ItemId = dto.ItemId,
                Type = StockMovementType.Transfer,
                Quantity = dto.Quantity,
                CreatedBy = NormalizeActor(createdBy),
                CreatedAt = DateTime.UtcNow,
            };
            _inventoryDb.StockMovements.Add(movement);

            await _inventoryDb.SaveChangesAsync();
            await transaction.CommitAsync();

            // Post-commit only: a rolled-back transfer must not invalidate
            // anything, so both legs are published after the commit. Stage 31
            // Крок 3: the absolute post-change quantity of each leg travels
            // with the event, plus the movement fact for the projection.
            await _stockFacts.PublishStockLevelChangedAsync(dto.FromWarehouseId, dto.ItemId, source.Quantity);
            await _stockFacts.PublishStockLevelChangedAsync(dto.ToWarehouseId, dto.ItemId, target.Quantity);
            await _stockFacts.PublishStockMovementRecordedAsync(movement);

            var item = await _catalog.GetItemAsync(dto.ItemId);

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

    // Stage 22/23 + 30 Крок 6: projections are eventual and must never break
    // the write path. The contract is journaled after the business change is
    // committed (decision D1), so a failure to publish only means the read
    // side waits for a rebuild/reconcile.
    private async Task PublishWarehouseChangedAsync(Warehouse warehouse, WarehouseChangeType changeType)
    {
        try
        {
            await _publisher.PublishAsync(new WarehouseChangedIntegrationEvent
            {
                WarehouseId = warehouse.Id,
                Name = warehouse.Name,
                Location = warehouse.Location,
                ChangeType = changeType,
                OccurredAt = DateTime.UtcNow,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish WarehouseChangedIntegrationEvent ({ChangeType}) for warehouse {WarehouseId}.",
                changeType,
                warehouse.Id);
        }
    }

    // The stock-level/movement fact publishers moved to IStockFactPublisher
    // (Stage 31 Крок 3): every Inventory write path shares one publish pattern.
    // WarehouseChanged stays private — it has no cross-path consumer yet.

    private static string NormalizeActor(string createdBy)
        => string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim();
}

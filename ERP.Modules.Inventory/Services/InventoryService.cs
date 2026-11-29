using ERP.Core.Data;
using ERP.Core.Events;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Inventory.Services;

public class InventoryService(
    InventoryDbContext inventoryDb,
    CoreDbContext coreDb,
    IMediator mediator,
    ILogger<InventoryService> logger) : IInventoryService
{
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly IMediator _mediator = mediator;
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

    // Journal (Stage 15.3): newest first, warehouse filter matches either leg
    // (a transfer belongs to both sides' history). Names are joined from the
    // Inventory and Core contexts — same read-join pattern as stocks.
    public async Task<PagedResult<StockMovementDto>> GetMovementsAsync(StockMovementQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _inventoryDb.StockMovements.AsNoTracking().AsQueryable();
        if (query.WarehouseId.HasValue)
        {
            var warehouseId = query.WarehouseId.Value;
            filtered = filtered.Where(m =>
                m.SourceWarehouseId == warehouseId || m.TargetWarehouseId == warehouseId);
        }
        if (query.Type.HasValue)
        {
            filtered = filtered.Where(m => m.Type == query.Type.Value);
        }
        if (query.FromDate.HasValue)
        {
            filtered = filtered.Where(m => m.CreatedAt >= EnsureUtc(query.FromDate.Value));
        }
        if (query.ToDate.HasValue)
        {
            filtered = filtered.Where(m => m.CreatedAt <= EnsureUtc(query.ToDate.Value));
        }

        var total = await filtered.CountAsync();

        var rows = await filtered
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var warehouseIds = rows.Select(m => m.SourceWarehouseId)
            .Concat(rows.Where(m => m.TargetWarehouseId.HasValue).Select(m => m.TargetWarehouseId!.Value))
            .Distinct()
            .ToList();
        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id);

        var itemIds = rows.Select(m => m.ItemId).Distinct().ToList();
        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        return new PagedResult<StockMovementDto>
        {
            Items = rows.Select(m =>
            {
                warehouses.TryGetValue(m.SourceWarehouseId, out var source);
                warehouses.TryGetValue(m.TargetWarehouseId ?? -1, out var target);
                items.TryGetValue(m.ItemId, out var item);
                return new StockMovementDto
                {
                    Id = m.Id,
                    Type = m.Type,
                    Quantity = m.Quantity,
                    CreatedBy = m.CreatedBy,
                    CreatedAt = m.CreatedAt,
                    ItemId = m.ItemId,
                    ItemCode = item?.Code ?? "—",
                    ItemName = item?.Name ?? "—",
                    SourceWarehouseId = m.SourceWarehouseId,
                    SourceWarehouseName = source?.Name ?? "—",
                    TargetWarehouseId = m.TargetWarehouseId,
                    TargetWarehouseName = target?.Name,
                    Reference = m.Reference,
                };
            }).ToList(),
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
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
        await PublishStockLevelChangedAsync(dto.WarehouseId, dto.ItemId);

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

            // Post-commit only: a rolled-back transfer must not invalidate
            // anything, so both legs are published after the commit.
            await PublishStockLevelChangedAsync(dto.FromWarehouseId, dto.ItemId);
            await PublishStockLevelChangedAsync(dto.ToWarehouseId, dto.ItemId);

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

    // Stage 22: projections are eventual and must never break the write path.
    // AuditNotificationPublisher rethrows handler failures, so every publish is
    // wrapped here; a lost invalidation is repaired by the rebuild/reconcile step.
    private async Task PublishWarehouseChangedAsync(Warehouse warehouse, WarehouseChangeType changeType)
    {
        try
        {
            await _mediator.Publish(new WarehouseChangedEvent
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
                "Failed to publish WarehouseChangedEvent ({ChangeType}) for warehouse {WarehouseId}.",
                changeType,
                warehouse.Id);
        }
    }

    private async Task PublishStockLevelChangedAsync(int warehouseId, int itemId)
    {
        try
        {
            await _mediator.Publish(new StockLevelChangedEvent
            {
                WarehouseId = warehouseId,
                ItemId = itemId,
                OccurredAt = DateTime.UtcNow,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish StockLevelChangedEvent for warehouse {WarehouseId}, item {ItemId}.",
                warehouseId,
                itemId);
        }
    }

    private static string NormalizeActor(string createdBy)
        => string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim();

    // Npgsql rejects Unspecified-Kind parameters against timestamptz columns
    // (HTTP 500); normalize so any client date shape is safe to compare.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}

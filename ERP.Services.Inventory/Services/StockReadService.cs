using ERP.Contracts.Core;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ERP.Services.Inventory.Services;

/// <inheritdoc cref="IStockReadService"/>
public sealed class StockReadService(
    InventoryDbContext inventoryDb,
    ICatalogReader catalog) : IStockReadService
{
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly ICatalogReader _catalog = catalog;

    public async Task<IReadOnlyList<StockDto>> GetStockLevelsAsync(
        int warehouseId, CancellationToken cancellationToken = default)
    {
        // The warehouse is the 404 gate: an unknown warehouse must not silently
        // return an empty list (same contract as the retired Analytics query).
        var warehouse = await _inventoryDb.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == warehouseId, cancellationToken)
            ?? throw new KeyNotFoundException($"Склад з Id={warehouseId} не знайдено.");

        var stocks = await _inventoryDb.Stocks
            .AsNoTracking()
            .Where(s => s.WarehouseId == warehouseId)
            .OrderBy(s => s.Id)
            .ToListAsync(cancellationToken);

        var items = (await _catalog.GetItemsAsync(stocks.Select(s => s.ItemId), cancellationToken))
            .ToDictionary(i => i.Id);

        return stocks
            .Select(s =>
            {
                var item = items.GetValueOrDefault(s.ItemId);
                return new StockDto
                {
                    Id = s.Id,
                    WarehouseName = warehouse.Name,
                    ItemId = s.ItemId,
                    ItemName = item?.Name ?? "—",
                    ItemCode = item?.Code ?? "—",
                    Quantity = s.Quantity,
                };
            })
            .ToList();
    }

    public async Task<PagedResult<StockMovementDto>> GetMovementsAsync(
        StockMovementQuery query, CancellationToken cancellationToken = default)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _inventoryDb.StockMovements.AsNoTracking().AsQueryable();

        if (query.WarehouseId.HasValue)
        {
            var warehouseId = query.WarehouseId.Value;
            // A transfer belongs to both sides' history (same rule as the journal).
            filtered = filtered.Where(m =>
                m.SourceWarehouseId == warehouseId || m.TargetWarehouseId == warehouseId);
        }

        if (query.Type.HasValue)
            filtered = filtered.Where(m => m.Type == query.Type.Value);

        if (query.FromDate.HasValue)
            filtered = filtered.Where(m => m.CreatedAt >= EnsureUtc(query.FromDate.Value));

        if (query.ToDate.HasValue)
            filtered = filtered.Where(m => m.CreatedAt <= EnsureUtc(query.ToDate.Value));

        var total = await filtered.CountAsync(cancellationToken);

        var rows = await filtered
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new
            {
                m.Id,
                m.Type,
                m.Quantity,
                m.CreatedBy,
                m.CreatedAt,
                m.ItemId,
                m.SourceWarehouseId,
                m.TargetWarehouseId,
                m.Reference,
            })
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return new PagedResult<StockMovementDto>
            {
                Items = [],
                TotalCount = total,
                Page = page,
                PageSize = pageSize,
            };
        }

        var warehouseIds = rows
            .SelectMany(m => new[] { m.SourceWarehouseId, m.TargetWarehouseId ?? 0 })
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);

        var itemIds = rows.Select(m => m.ItemId).Distinct().ToList();
        var items = (await _catalog.GetItemsAsync(itemIds, cancellationToken))
            .ToDictionary(i => i.Id);

        var dtos = rows
            .Select(m =>
            {
                var item = items.GetValueOrDefault(m.ItemId);
                return new StockMovementDto
                {
                    Id = m.Id,
                    Type = m.Type,
                    Quantity = m.Quantity,
                    CreatedBy = m.CreatedBy,
                    CreatedAt = m.CreatedAt,
                    ItemId = m.ItemId,
                    // Parity with the retired Analytics read model: a missing
                    // catalog/warehouse name degrades to "—", not "".
                    ItemCode = item?.Code ?? "—",
                    ItemName = item?.Name ?? "—",
                    SourceWarehouseId = m.SourceWarehouseId,
                    SourceWarehouseName = warehouses.GetValueOrDefault(m.SourceWarehouseId, "—"),
                    TargetWarehouseId = m.TargetWarehouseId,
                    TargetWarehouseName = m.TargetWarehouseId.HasValue
                        ? warehouses.GetValueOrDefault(m.TargetWarehouseId.Value, "—")
                        : null,
                    Reference = m.Reference,
                };
            })
            .ToList();

        return new PagedResult<StockMovementDto>
        {
            Items = dtos,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    // The frontend date picker sends bare local bounds ("2026-10-16T00:00:00",
    // no offset); Npgsql rejects DateTimeKind.Unspecified against timestamptz.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Projects source data (core/inventory/sales) into the
/// <see cref="AnalyticsDbContext"/> read models (Stage 22, Step 4). Source
/// reads are always <c>AsNoTracking</c>; upserts are written into the
/// analytics context. Every operation is idempotent — re-projecting the same
/// id never creates duplicate read rows.
/// </summary>
public sealed class ReadModelProjector : IReadModelProjector
{
    private const string MissingName = "—";
    private const int NoWarehouseId = 0;

    private readonly CoreDbContext _coreDb;
    private readonly InventoryDbContext _inventoryDb;
    private readonly SalesDbContext _salesDb;
    private readonly AnalyticsDbContext _analyticsDb;
    private readonly IOptions<AnalyticsOptions> _options;
    private readonly ILogger<ReadModelProjector> _logger;
    private readonly MovementProjectionGate _movementGate;

    public ReadModelProjector(
        CoreDbContext coreDb,
        InventoryDbContext inventoryDb,
        SalesDbContext salesDb,
        AnalyticsDbContext analyticsDb,
        IOptions<AnalyticsOptions> options,
        ILogger<ReadModelProjector> logger,
        MovementProjectionGate movementGate)
    {
        _coreDb = coreDb;
        _inventoryDb = inventoryDb;
        _salesDb = salesDb;
        _analyticsDb = analyticsDb;
        _options = options;
        _logger = logger;
        _movementGate = movementGate;
    }

    /// <inheritdoc/>
    public async Task ProjectItemAsync(int itemId, bool deleted = false)
    {
        var item = await _coreDb.Items
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == itemId);

        if (item is null || deleted)
        {
            // The item is gone (or was deleted): remove the read row and the
            // stock-level rows that referenced it.
            await _analyticsDb.ItemReadModels
                .Where(r => r.ItemId == itemId)
                .ExecuteDeleteAsync();

            await _analyticsDb.StockLevelReadModels
                .Where(s => s.ItemId == itemId)
                .ExecuteDeleteAsync();

            await _analyticsDb.SaveChangesAsync();
            return;
        }

        var readModel = await _analyticsDb.ItemReadModels
            .FirstOrDefaultAsync(r => r.ItemId == itemId);

        if (readModel is null)
        {
            _analyticsDb.ItemReadModels.Add(new ItemReadModel
            {
                ItemId = itemId,
                Code = item.Code,
                Name = item.Name,
                BasePrice = item.BasePrice,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.Code = item.Code;
            readModel.Name = item.Name;
            readModel.BasePrice = item.BasePrice;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        // Refresh the ItemCode/ItemName snapshots in the stock-level rows that
        // reference this item.
        var stockRows = await _analyticsDb.StockLevelReadModels
            .Where(s => s.ItemId == itemId)
            .ToListAsync();

        foreach (var row in stockRows)
        {
            row.ItemCode = item.Code;
            row.ItemName = item.Name;
            row.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectWarehouseAsync(int warehouseId, bool deleted = false)
    {
        var warehouse = await _inventoryDb.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == warehouseId);

        if (warehouse is null || deleted)
        {
            // The warehouse is gone (or was deleted): remove the read row and
            // its stock-level rows. Movements are append-only audit records,
            // so they are left untouched.
            await _analyticsDb.WarehouseReadModels
                .Where(r => r.WarehouseId == warehouseId)
                .ExecuteDeleteAsync();

            await _analyticsDb.StockLevelReadModels
                .Where(s => s.WarehouseId == warehouseId)
                .ExecuteDeleteAsync();

            await _analyticsDb.SaveChangesAsync();
            return;
        }

        var readModel = await _analyticsDb.WarehouseReadModels
            .FirstOrDefaultAsync(r => r.WarehouseId == warehouseId);

        if (readModel is null)
        {
            _analyticsDb.WarehouseReadModels.Add(new WarehouseReadModel
            {
                WarehouseId = warehouseId,
                Name = warehouse.Name,
                Location = warehouse.Location,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.Name = warehouse.Name;
            readModel.Location = warehouse.Location;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectStockLevelAsync(int warehouseId, int itemId)
    {
        var stock = await _inventoryDb.Stocks
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);

        if (stock is null)
        {
            await _analyticsDb.StockLevelReadModels
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ExecuteDeleteAsync();

            await _analyticsDb.SaveChangesAsync();
            return;
        }

        var item = await _coreDb.Items
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == itemId);
        var warehouse = await _inventoryDb.Warehouses
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == warehouseId);

        var readModel = await _analyticsDb.StockLevelReadModels
            .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);

        if (readModel is null)
        {
            _analyticsDb.StockLevelReadModels.Add(new StockLevelReadModel
            {
                WarehouseId = warehouseId,
                ItemId = itemId,
                WarehouseName = warehouse?.Name ?? MissingName,
                ItemCode = item?.Code ?? MissingName,
                ItemName = item?.Name ?? MissingName,
                Quantity = stock.Quantity,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.WarehouseName = warehouse?.Name ?? MissingName;
            readModel.ItemCode = item?.Code ?? MissingName;
            readModel.ItemName = item?.Name ?? MissingName;
            readModel.Quantity = stock.Quantity;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectOrderAsync(int orderId)
    {
        var order = await _salesDb.Orders
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == orderId);

        if (order is null)
        {
            // The order no longer exists: remove the read row.
            await _analyticsDb.OrderReadModels
                .Where(o => o.OrderId == orderId)
                .ExecuteDeleteAsync();

            await _analyticsDb.SaveChangesAsync();
            return;
        }

        var items = await _salesDb.OrderItems
            .AsNoTracking()
            .Where(i => i.OrderId == orderId)
            .ToListAsync();

        // Legacy orders (created before the warehouse column) have no
        // warehouse; the read model requires a non-null int, so they are
        // projected with the placeholder warehouse 0 and a "—" name and their
        // stock-level rows are not refreshed (there is nothing to refresh).
        var warehouseId = order.WarehouseId ?? NoWarehouseId;
        var warehouseReadModel = await _analyticsDb.WarehouseReadModels
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.WarehouseId == warehouseId);

        var readModel = await _analyticsDb.OrderReadModels
            .FirstOrDefaultAsync(o => o.OrderId == orderId);

        if (readModel is null)
        {
            _analyticsDb.OrderReadModels.Add(new OrderReadModel
            {
                OrderId = orderId,
                UserId = order.UserId,
                CustomerId = order.CustomerId,
                CustomerName = string.IsNullOrWhiteSpace(order.CustomerName)
                    ? MissingName : order.CustomerName,
                CustomerPhone = string.IsNullOrWhiteSpace(order.CustomerPhone)
                    ? MissingName : order.CustomerPhone,
                Status = order.Status,
                WarehouseId = warehouseId,
                WarehouseName = warehouseReadModel?.Name ?? MissingName,
                TotalAmount = order.TotalAmount,
                ItemsCount = items.Count,
                CreatedAt = order.CreatedAt,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.UserId = order.UserId;
            readModel.CustomerId = order.CustomerId;
            readModel.CustomerName = string.IsNullOrWhiteSpace(order.CustomerName)
                ? MissingName : order.CustomerName;
            readModel.CustomerPhone = string.IsNullOrWhiteSpace(order.CustomerPhone)
                ? MissingName : order.CustomerPhone;
            readModel.Status = order.Status;
            readModel.WarehouseId = warehouseId;
            readModel.WarehouseName = warehouseReadModel?.Name ?? MissingName;
            readModel.TotalAmount = order.TotalAmount;
            readModel.ItemsCount = items.Count;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();

        // The order's stock write (deduction/restoration) was already committed,
        // so refresh the stock-level rows for the order's warehouse and items.
        if (order.WarehouseId is not null)
        {
            foreach (var item in items)
            {
                await ProjectStockLevelAsync(order.WarehouseId.Value, item.ItemId);
            }
        }
    }

    /// <inheritdoc/>
    public async Task ProjectPendingMovementsAsync(CancellationToken cancellationToken = default)
    {
        // The queue worker and the safety-net sweep must not drain the same
        // checkpoint concurrently; the gate is process-wide (singleton).
        await _movementGate.WaitAsync(cancellationToken);
        try
        {
            await ProjectPendingMovementsCoreAsync(cancellationToken);
        }
        finally
        {
            _movementGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task ProjectMovementAsync(
        int movementId, CancellationToken cancellationToken = default)
    {
        // Serialize with the journal drain: both may try to insert the same
        // MovementId when reconciliation runs while the worker is draining.
        await _movementGate.WaitAsync(cancellationToken);
        try
        {
            var movement = await _inventoryDb.StockMovements
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == movementId, cancellationToken);

            if (movement is null)
            {
                await _analyticsDb.StockMovementReadModels
                    .Where(r => r.MovementId == movementId)
                    .ExecuteDeleteAsync(cancellationToken);
                return;
            }

            await UpsertMovementsAsync([movement], saveChanges: true, cancellationToken);
        }
        finally
        {
            _movementGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task RebuildMovementsAsync(CancellationToken cancellationToken = default)
    {
        // Delete + checkpoint reset + drain is one serialized operation: a
        // concurrent drain would advance the checkpoint between the delete and
        // the reset and leave the read model empty.
        await _movementGate.WaitAsync(cancellationToken);
        try
        {
            await _analyticsDb.StockMovementReadModels.ExecuteDeleteAsync(cancellationToken);

            var checkpoint = await GetOrCreateCheckpointAsync(cancellationToken);
            checkpoint.LastSourceId = null;
            checkpoint.LastSourceAt = null;
            checkpoint.IsInitialized = false;
            checkpoint.UpdatedAt = DateTime.UtcNow;
            await _analyticsDb.SaveChangesAsync(cancellationToken);

            await ProjectPendingMovementsCoreAsync(cancellationToken);
        }
        finally
        {
            _movementGate.Release();
        }
    }

    private async Task ProjectPendingMovementsCoreAsync(CancellationToken cancellationToken)
    {
        var checkpoint = await GetOrCreateCheckpointAsync(cancellationToken);
        var lastSourceId = checkpoint.LastSourceId ?? 0;
        var batchSize = Math.Max(_options.Value.RebuildBatchSize, 1);

        while (true)
        {
            var movements = await _inventoryDb.StockMovements
                .AsNoTracking()
                .Where(m => m.Id > lastSourceId)
                .OrderBy(m => m.Id)
                .Take(batchSize)
                .ToListAsync(cancellationToken);

            if (movements.Count == 0)
            {
                break;
            }

            await UpsertMovementsAsync(movements, saveChanges: false, cancellationToken);

            var batchMaxId = movements.Max(m => m.Id);
            var batchMaxCreatedAt = movements.Max(m => m.CreatedAt);

            // Advance the checkpoint in the same transaction as the batch, so
            // a failure rolls back both and the batch is retried on replay.
            checkpoint.LastSourceId = batchMaxId;
            checkpoint.LastSourceAt = batchMaxCreatedAt;
            checkpoint.LastSuccessAt = DateTime.UtcNow;
            checkpoint.UpdatedAt = DateTime.UtcNow;

            await _analyticsDb.SaveChangesAsync(cancellationToken);
            _logger.LogDebug(
                "Projected {Count} stock movements up to id {LastId}.",
                movements.Count,
                batchMaxId);
            lastSourceId = batchMaxId;
        }
    }

    // Shared by the journal drain, the single-movement repair and the rebuild.
    // Rows already present are refreshed in place; the name snapshots are kept
    // as first projected (the read-model snapshot policy).
    private async Task UpsertMovementsAsync(
        IReadOnlyList<StockMovement> movements,
        bool saveChanges,
        CancellationToken cancellationToken)
    {
        var itemIds = movements.Select(m => m.ItemId).Distinct().ToList();
        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, cancellationToken);

        var warehouseIds = new HashSet<int>();
        foreach (var m in movements)
        {
            warehouseIds.Add(m.SourceWarehouseId);
            if (m.TargetWarehouseId is not null)
            {
                warehouseIds.Add(m.TargetWarehouseId.Value);
            }
        }

        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, cancellationToken);

        var movementIds = movements.Select(m => m.Id).ToList();
        var existing = await _analyticsDb.StockMovementReadModels
            .Where(r => movementIds.Contains(r.MovementId))
            .ToDictionaryAsync(r => r.MovementId, cancellationToken);

        foreach (var m in movements)
        {
            var item = items.TryGetValue(m.ItemId, out var itemValue) ? itemValue : null;
            var sourceWarehouse = warehouses.TryGetValue(m.SourceWarehouseId, out var sourceWarehouseValue)
                ? sourceWarehouseValue
                : null;
            var targetWarehouse = m.TargetWarehouseId is not null
                && warehouses.TryGetValue(m.TargetWarehouseId.Value, out var targetWarehouseValue)
                ? targetWarehouseValue
                : null;

            var readModel = existing.TryGetValue(m.Id, out var existingModel) ? existingModel : null;

            if (readModel is null)
            {
                _analyticsDb.StockMovementReadModels.Add(new StockMovementReadModel
                {
                    MovementId = m.Id,
                    Type = m.Type,
                    Quantity = m.Quantity,
                    CreatedBy = m.CreatedBy,
                    CreatedAt = m.CreatedAt,
                    ItemId = m.ItemId,
                    ItemCode = item?.Code ?? MissingName,
                    ItemName = item?.Name ?? MissingName,
                    SourceWarehouseId = m.SourceWarehouseId,
                    SourceWarehouseName = sourceWarehouse?.Name ?? MissingName,
                    TargetWarehouseId = m.TargetWarehouseId,
                    TargetWarehouseName = targetWarehouse?.Name,
                    Reference = m.Reference,
                    ProjectedAt = DateTime.UtcNow,
                });
            }
            else
            {
                // Replay: refresh the row in place (names stay as they
                // were at first projection, per the read model contract).
                readModel.Type = m.Type;
                readModel.Quantity = m.Quantity;
                readModel.CreatedBy = m.CreatedBy;
                readModel.CreatedAt = m.CreatedAt;
                readModel.ItemId = m.ItemId;
                readModel.SourceWarehouseId = m.SourceWarehouseId;
                readModel.TargetWarehouseId = m.TargetWarehouseId;
                readModel.Reference = m.Reference;
            }
        }

        if (saveChanges)
        {
            await _analyticsDb.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<ProjectionCheckpoint> GetOrCreateCheckpointAsync(
        CancellationToken cancellationToken)
    {
        var checkpoint = await _analyticsDb.ProjectionCheckpoints
            .FirstOrDefaultAsync(c => c.Name == ProjectionNames.StockMovements, cancellationToken);

        if (checkpoint is not null)
        {
            return checkpoint;
        }

        // The migration seeds the rows; a missing row is a data error -
        // recreate it so the projection can still run.
        checkpoint = new ProjectionCheckpoint { Name = ProjectionNames.StockMovements };
        _analyticsDb.ProjectionCheckpoints.Add(checkpoint);
        await _analyticsDb.SaveChangesAsync(cancellationToken);
        return checkpoint;
    }
}

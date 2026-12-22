using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Projects normalized facts (live events or journal replay — see
/// <see cref="ProjectionData"/>) into the <see cref="AnalyticsDbContext"/>
/// read models (Stage 22, Step 4; rewritten by Stage 31 Крок 3). The projector
/// reads nothing but the analytics context: every fact arrives as a payload and
/// the denormalized item/warehouse names are resolved from the Analytics read
/// models themselves — no source schema, no foreign <c>DbContext</c>. Every
/// operation is idempotent: re-projecting the same key never creates duplicate
/// read rows.
/// </summary>
public sealed class ReadModelProjector(
    AnalyticsDbContext analyticsDb,
    MovementProjectionGate movementGate) : IReadModelProjector
{
    private const string MissingName = "—";

    private readonly AnalyticsDbContext _analyticsDb = analyticsDb;
    private readonly MovementProjectionGate _movementGate = movementGate;

    /// <inheritdoc/>
    public async Task ProjectItemAsync(ItemProjectionData data)
    {
        var readModel = await _analyticsDb.ItemReadModels
            .FirstOrDefaultAsync(r => r.ItemId == data.ItemId);

        if (readModel is null)
        {
            _analyticsDb.ItemReadModels.Add(new ItemReadModel
            {
                ItemId = data.ItemId,
                Code = data.Code,
                Name = data.Name,
                BasePrice = data.BasePrice,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.Code = data.Code;
            readModel.Name = data.Name;
            readModel.BasePrice = data.BasePrice;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        // Refresh the ItemCode/ItemName snapshots in the stock-level rows
        // that reference this item.
        var stockRows = await _analyticsDb.StockLevelReadModels
            .Where(s => s.ItemId == data.ItemId)
            .ToListAsync();

        foreach (var row in stockRows)
        {
            row.ItemCode = data.Code;
            row.ItemName = data.Name;
            row.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectWarehouseAsync(WarehouseProjectionData data)
    {
        if (data.Deleted)
        {
            // Movements are append-only audit records: left untouched.
            await _analyticsDb.WarehouseReadModels
                .Where(r => r.WarehouseId == data.WarehouseId)
                .ExecuteDeleteAsync();

            await _analyticsDb.StockLevelReadModels
                .Where(s => s.WarehouseId == data.WarehouseId)
                .ExecuteDeleteAsync();

            await _analyticsDb.SaveChangesAsync();
            return;
        }

        var readModel = await _analyticsDb.WarehouseReadModels
            .FirstOrDefaultAsync(r => r.WarehouseId == data.WarehouseId);

        if (readModel is null)
        {
            _analyticsDb.WarehouseReadModels.Add(new WarehouseReadModel
            {
                WarehouseId = data.WarehouseId,
                Name = data.Name,
                Location = data.Location,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.Name = data.Name;
            readModel.Location = data.Location;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectStockLevelAsync(StockLevelProjectionData data)
    {
        // Names come from the Analytics read models — the projector never
        // reads a source schema.
        var item = await _analyticsDb.ItemReadModels
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.ItemId == data.ItemId);
        var warehouse = await _analyticsDb.WarehouseReadModels
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.WarehouseId == data.WarehouseId);

        var readModel = await _analyticsDb.StockLevelReadModels
            .FirstOrDefaultAsync(s => s.WarehouseId == data.WarehouseId && s.ItemId == data.ItemId);

        if (readModel is null)
        {
            _analyticsDb.StockLevelReadModels.Add(new StockLevelReadModel
            {
                WarehouseId = data.WarehouseId,
                ItemId = data.ItemId,
                WarehouseName = warehouse?.Name ?? MissingName,
                ItemCode = item?.Code ?? MissingName,
                ItemName = item?.Name ?? MissingName,
                Quantity = data.Quantity,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.WarehouseName = warehouse?.Name ?? MissingName;
            readModel.ItemCode = item?.Code ?? MissingName;
            readModel.ItemName = item?.Name ?? MissingName;
            readModel.Quantity = data.Quantity;
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectOrderAsync(OrderProjectionData data)
    {
        var warehouseReadModel = await _analyticsDb.WarehouseReadModels
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.WarehouseId == data.WarehouseId);

        var readModel = await _analyticsDb.OrderReadModels
            .FirstOrDefaultAsync(o => o.OrderId == data.OrderId);

        if (readModel is null)
        {
            _analyticsDb.OrderReadModels.Add(new OrderReadModel
            {
                OrderId = data.OrderId,
                UserId = data.UserId,
                CustomerId = data.CustomerId,
                CustomerName = string.IsNullOrWhiteSpace(data.CustomerName)
                    ? MissingName : data.CustomerName,
                CustomerPhone = string.IsNullOrWhiteSpace(data.CustomerPhone)
                    ? MissingName : data.CustomerPhone,
                Status = data.Status,
                WarehouseId = data.WarehouseId,
                WarehouseName = warehouseReadModel?.Name ?? MissingName,
                TotalAmount = data.TotalAmount,
                ItemsCount = data.ItemsCount,
                CreatedAt = data.CreatedAt,
                UpdatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            readModel.UserId = data.UserId;
            readModel.CustomerId = data.CustomerId;
            readModel.CustomerName = string.IsNullOrWhiteSpace(data.CustomerName)
                ? MissingName : data.CustomerName;
            readModel.CustomerPhone = string.IsNullOrWhiteSpace(data.CustomerPhone)
                ? MissingName : data.CustomerPhone;
            // Status is deliberately NOT overwritten here: transitions belong
            // to ProjectOrderStatusAsync, so a redelivered OrderCommitted can
            // never regress a row that already moved to Paid/Cancelled.
            readModel.WarehouseId = data.WarehouseId;
            readModel.WarehouseName = warehouseReadModel?.Name ?? MissingName;
            readModel.TotalAmount = data.TotalAmount;
            readModel.ItemsCount = data.ItemsCount;
            // CreatedAt stays as first projected: a redelivered commit must not
            // move the order's creation moment.
            readModel.UpdatedAt = DateTime.UtcNow;
        }

        await _analyticsDb.SaveChangesAsync();

        // No stock-level refresh here: the order's stock write is published as
        // StockLevelChanged facts by the Inventory post-commit cascade.
    }

    /// <inheritdoc/>
    public async Task ProjectOrderStatusAsync(OrderStatusProjectionData data)
    {
        var readModel = await _analyticsDb.OrderReadModels
            .FirstOrDefaultAsync(o => o.OrderId == data.OrderId);

        if (readModel is null)
        {
            // OrderCommitted always projects the row before any transition
            // arrives; a missing row means a journal gap — rebuild/reconcile
            // repair it, a blind insert would invent the order's fields.
            return;
        }

        readModel.Status = data.Status;
        readModel.UpdatedAt = DateTime.UtcNow;
        await _analyticsDb.SaveChangesAsync();
    }

    /// <inheritdoc/>
    public async Task ProjectMovementAsync(
        MovementProjectionData data,
        CancellationToken cancellationToken = default)
    {
        // Serialize with the journal replay/sweep and the single-movement
        // repairs: several paths may try to upsert the same MovementId when a
        // repair races the live projection.
        await _movementGate.WaitAsync(cancellationToken);
        try
        {
            var item = await _analyticsDb.ItemReadModels
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.ItemId == data.ItemId, cancellationToken);
            var sourceWarehouse = await _analyticsDb.WarehouseReadModels
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    r => r.WarehouseId == data.SourceWarehouseId, cancellationToken);

            WarehouseReadModel? targetWarehouse = null;
            if (data.TargetWarehouseId is not null)
            {
                targetWarehouse = await _analyticsDb.WarehouseReadModels
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.WarehouseId == data.TargetWarehouseId.Value, cancellationToken);
            }

            var readModel = await _analyticsDb.StockMovementReadModels
                .FirstOrDefaultAsync(r => r.MovementId == data.MovementId, cancellationToken);

            if (readModel is null)
            {
                _analyticsDb.StockMovementReadModels.Add(new StockMovementReadModel
                {
                    MovementId = data.MovementId,
                    Type = data.Type,
                    Quantity = data.Quantity,
                    CreatedBy = data.CreatedBy,
                    CreatedAt = data.CreatedAt,
                    ItemId = data.ItemId,
                    ItemCode = item?.Code ?? MissingName,
                    ItemName = item?.Name ?? MissingName,
                    SourceWarehouseId = data.SourceWarehouseId,
                    SourceWarehouseName = sourceWarehouse?.Name ?? MissingName,
                    TargetWarehouseId = data.TargetWarehouseId,
                    TargetWarehouseName = targetWarehouse?.Name,
                    Reference = data.Reference,
                    ProjectedAt = DateTime.UtcNow,
                });
            }
            else
            {
                // Replay: refresh the row in place (names stay as they were at
                // first projection, per the read-model snapshot policy).
                readModel.Type = data.Type;
                readModel.Quantity = data.Quantity;
                readModel.CreatedBy = data.CreatedBy;
                readModel.CreatedAt = data.CreatedAt;
                readModel.ItemId = data.ItemId;
                readModel.SourceWarehouseId = data.SourceWarehouseId;
                readModel.TargetWarehouseId = data.TargetWarehouseId;
                readModel.Reference = data.Reference;
                readModel.ProjectedAt = DateTime.UtcNow;
            }

            await _analyticsDb.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            _movementGate.Release();
        }
    }
}

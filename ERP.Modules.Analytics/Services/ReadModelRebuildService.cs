using ERP.Core.Data;
using ERP.Core.Exceptions;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Rebuilds the analytics read models from their source schemas (Stage 22,
/// Step 6). Used after the migration, after data imports, or to recover from a
/// lost projection. Source schemas are read only; the analytics schema is the
/// only thing written. Runs are serialized by <see cref="ReadModelRebuildGate"/>.
/// </summary>
public interface IReadModelRebuildService
{
    /// <summary>Rebuilds every projection in dependency order.</summary>
    Task<ReadModelRebuildDto> RebuildAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rebuilds only the requested projections (case-insensitive). Unknown
    /// names throw <see cref="InvalidOperationException"/> (HTTP 400); the
    /// projections always run in dependency order, not caller order.
    /// </summary>
    Task<ReadModelRebuildDto> RebuildAsync(
        IReadOnlyCollection<string> projections,
        CancellationToken cancellationToken = default);
}

public sealed class ReadModelRebuildService(
    AnalyticsDbContext analyticsDb,
    CoreDbContext coreDb,
    InventoryDbContext inventoryDb,
    SalesDbContext salesDb,
    IReadModelProjector projector,
    IOptions<AnalyticsOptions> options,
    ReadModelRebuildGate gate,
    ILogger<ReadModelRebuildService> logger) : IReadModelRebuildService
{
    private const string MissingName = "—";
    private const int NoWarehouseId = 0;

    // Dependencies: stock levels read names from the projected items and
    // warehouses, orders read the projected warehouse name. Rebuilding in this
    // order keeps a full rebuild consistent at every step.
    private static readonly string[] CanonicalOrder =
    [
        ProjectionNames.Items,
        ProjectionNames.Warehouses,
        ProjectionNames.StockLevels,
        ProjectionNames.StockMovements,
        ProjectionNames.Orders,
    ];

    private readonly AnalyticsDbContext _analyticsDb = analyticsDb;
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly IReadModelProjector _projector = projector;
    private readonly IOptions<AnalyticsOptions> _options = options;
    private readonly ReadModelRebuildGate _gate = gate;
    private readonly ILogger<ReadModelRebuildService> _logger = logger;

    private int BatchSize => Math.Max(_options.Value.RebuildBatchSize, 1);

    public Task<ReadModelRebuildDto> RebuildAllAsync(CancellationToken cancellationToken = default)
        => RebuildAsync(ProjectionNames.All, cancellationToken);

    public async Task<ReadModelRebuildDto> RebuildAsync(
        IReadOnlyCollection<string> projections,
        CancellationToken cancellationToken = default)
    {
        // Validate before taking the gate: an unknown name is a client error,
        // not a reason to make the caller wait for a running rebuild.
        var selected = Normalize(projections);

        if (!_gate.TryEnter())
        {
            throw new OperationInProgressException(
                "Перебудова read-моделей уже виконується. Спробуйте пізніше.");
        }

        try
        {
            var startedAt = DateTime.UtcNow;
            var rebuilt = new List<ReadModelRebuildItemDto>(selected.Count);

            // Honest status while the rebuild runs (and after a crash): every
            // selected projection is uninitialized until it finishes.
            await MarkUninitializedAsync(selected, cancellationToken);

            foreach (var name in selected)
            {
                try
                {
                    var (rows, sourceCount) = name switch
                    {
                        ProjectionNames.Items => await RebuildItemsAsync(cancellationToken),
                        ProjectionNames.Warehouses => await RebuildWarehousesAsync(cancellationToken),
                        ProjectionNames.StockLevels => await RebuildStockLevelsAsync(cancellationToken),
                        ProjectionNames.StockMovements => await RebuildStockMovementsAsync(cancellationToken),
                        ProjectionNames.Orders => await RebuildOrdersAsync(cancellationToken),
                        _ => throw new InvalidOperationException(
                            $"Проєкцію '{name}' не підтримано."),
                    };

                    await MarkInitializedAsync(name, cancellationToken);
                    rebuilt.Add(new ReadModelRebuildItemDto
                    {
                        Name = name,
                        Rows = rows,
                        SourceCount = sourceCount,
                    });

                    _logger.LogInformation(
                        "Rebuilt read-model projection '{Projection}': {Rows} row(s).",
                        name,
                        rows);
                }
                catch (Exception ex)
                {
                    await RecordErrorAsync(name, ex, cancellationToken);
                    throw;
                }
            }

            return new ReadModelRebuildDto
            {
                StartedAt = startedAt,
                CompletedAt = DateTime.UtcNow,
                Projections = rebuilt,
            };
        }
        finally
        {
            _gate.Exit();
        }
    }

    private async Task<(int Rows, int SourceCount)> RebuildItemsAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.ItemReadModels.ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var rows = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await _coreDb.Items
                .AsNoTracking()
                .Where(i => i.Id > lastId)
                .OrderBy(i => i.Id)
                .Take(BatchSize)
                .Select(i => new { i.Id, i.Code, i.Name, i.BasePrice })
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            _analyticsDb.ItemReadModels.AddRange(batch.Select(i => new ItemReadModel
            {
                ItemId = i.Id,
                Code = i.Code,
                Name = i.Name,
                BasePrice = i.BasePrice,
                UpdatedAt = now,
            }));

            await _analyticsDb.SaveChangesAsync(cancellationToken);
            lastId = batch[^1].Id;
            rows += batch.Count;
        }

        return (rows, await _coreDb.Items.CountAsync(cancellationToken));
    }

    private async Task<(int Rows, int SourceCount)> RebuildWarehousesAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.WarehouseReadModels.ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var rows = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await _inventoryDb.Warehouses
                .AsNoTracking()
                .Where(w => w.Id > lastId)
                .OrderBy(w => w.Id)
                .Take(BatchSize)
                .Select(w => new { w.Id, w.Name, w.Location })
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            _analyticsDb.WarehouseReadModels.AddRange(batch.Select(w => new WarehouseReadModel
            {
                WarehouseId = w.Id,
                Name = w.Name,
                Location = w.Location,
                UpdatedAt = now,
            }));

            await _analyticsDb.SaveChangesAsync(cancellationToken);
            lastId = batch[^1].Id;
            rows += batch.Count;
        }

        return (rows, await _inventoryDb.Warehouses.CountAsync(cancellationToken));
    }

    private async Task<(int Rows, int SourceCount)> RebuildStockLevelsAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.StockLevelReadModels.ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var rows = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await _inventoryDb.Stocks
                .AsNoTracking()
                .Where(s => s.Id > lastId)
                .OrderBy(s => s.Id)
                .Take(BatchSize)
                .Select(s => new { s.Id, s.WarehouseId, s.ItemId, s.Quantity })
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            var itemIds = batch.Select(s => s.ItemId).Distinct().ToList();
            var items = await _coreDb.Items
                .AsNoTracking()
                .Where(i => itemIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, cancellationToken);

            var warehouseIds = batch.Select(s => s.WarehouseId).Distinct().ToList();
            var warehouses = await _inventoryDb.Warehouses
                .AsNoTracking()
                .Where(w => warehouseIds.Contains(w.Id))
                .ToDictionaryAsync(w => w.Id, cancellationToken);

            _analyticsDb.StockLevelReadModels.AddRange(batch.Select(s =>
            {
                items.TryGetValue(s.ItemId, out var item);
                warehouses.TryGetValue(s.WarehouseId, out var warehouse);
                return new StockLevelReadModel
                {
                    WarehouseId = s.WarehouseId,
                    ItemId = s.ItemId,
                    WarehouseName = warehouse?.Name ?? MissingName,
                    ItemCode = item?.Code ?? MissingName,
                    ItemName = item?.Name ?? MissingName,
                    Quantity = s.Quantity,
                    UpdatedAt = now,
                };
            }));

            await _analyticsDb.SaveChangesAsync(cancellationToken);
            lastId = batch[^1].Id;
            rows += batch.Count;
        }

        return (rows, await _inventoryDb.Stocks.CountAsync(cancellationToken));
    }

    private async Task<(int Rows, int SourceCount)> RebuildStockMovementsAsync(
        CancellationToken cancellationToken)
    {
        // Owned by the projector: the delete, checkpoint reset and journal
        // drain must hold the movement gate (shared with the queue worker and
        // the safety-net sweep).
        await _projector.RebuildMovementsAsync(cancellationToken);

        var rows = await _analyticsDb.StockMovementReadModels.CountAsync(cancellationToken);
        var sourceCount = await _inventoryDb.StockMovements.CountAsync(cancellationToken);
        return (rows, sourceCount);
    }

    private async Task<(int Rows, int SourceCount)> RebuildOrdersAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.OrderReadModels.ExecuteDeleteAsync(cancellationToken);

        var now = DateTime.UtcNow;
        var rows = 0;
        var lastId = 0;

        while (true)
        {
            var batch = await _salesDb.Orders
                .AsNoTracking()
                .Where(o => o.Id > lastId)
                .OrderBy(o => o.Id)
                .Take(BatchSize)
                .Select(o => new
                {
                    o.Id,
                    o.UserId,
                    o.CustomerId,
                    o.CustomerName,
                    o.CustomerPhone,
                    o.Status,
                    o.WarehouseId,
                    o.TotalAmount,
                    o.CreatedAt,
                })
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
            {
                break;
            }

            var orderIds = batch.Select(o => o.Id).ToList();
            var itemCounts = await _salesDb.OrderItems
                .AsNoTracking()
                .Where(i => orderIds.Contains(i.OrderId))
                .GroupBy(i => i.OrderId)
                .Select(g => new { OrderId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.OrderId, g => g.Count, cancellationToken);

            var warehouseIds = batch
                .Where(o => o.WarehouseId is not null)
                .Select(o => o.WarehouseId!.Value)
                .Distinct()
                .ToList();
            var warehouses = await _analyticsDb.WarehouseReadModels
                .AsNoTracking()
                .Where(w => warehouseIds.Contains(w.WarehouseId))
                .ToDictionaryAsync(w => w.WarehouseId, cancellationToken);

            _analyticsDb.OrderReadModels.AddRange(batch.Select(o =>
            {
                var warehouseId = o.WarehouseId ?? NoWarehouseId;
                warehouses.TryGetValue(warehouseId, out var warehouse);
                return new OrderReadModel
                {
                    OrderId = o.Id,
                    UserId = o.UserId,
                    CustomerId = o.CustomerId,
                    CustomerName = string.IsNullOrWhiteSpace(o.CustomerName)
                        ? MissingName : o.CustomerName,
                    CustomerPhone = string.IsNullOrWhiteSpace(o.CustomerPhone)
                        ? MissingName : o.CustomerPhone,
                    Status = o.Status,
                    WarehouseId = warehouseId,
                    WarehouseName = warehouse?.Name ?? MissingName,
                    TotalAmount = o.TotalAmount,
                    ItemsCount = itemCounts.TryGetValue(o.Id, out var count) ? count : 0,
                    CreatedAt = o.CreatedAt,
                    UpdatedAt = now,
                };
            }));

            await _analyticsDb.SaveChangesAsync(cancellationToken);
            lastId = batch[^1].Id;
            rows += batch.Count;
        }

        return (rows, await _salesDb.Orders.CountAsync(cancellationToken));
    }

    private async Task MarkUninitializedAsync(
        IReadOnlyList<string> projections, CancellationToken cancellationToken)
    {
        var checkpoints = await _analyticsDb.ProjectionCheckpoints
            .Where(c => projections.Contains(c.Name))
            .ToDictionaryAsync(c => c.Name, cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var name in projections)
        {
            if (!checkpoints.TryGetValue(name, out var checkpoint))
            {
                checkpoint = new ProjectionCheckpoint { Name = name };
                _analyticsDb.ProjectionCheckpoints.Add(checkpoint);
            }

            checkpoint.IsInitialized = false;
            checkpoint.LastError = null;
            checkpoint.UpdatedAt = now;
        }

        await _analyticsDb.SaveChangesAsync(cancellationToken);
    }

    private async Task MarkInitializedAsync(string name, CancellationToken cancellationToken)
    {
        var checkpoint = await _analyticsDb.ProjectionCheckpoints
            .FirstOrDefaultAsync(c => c.Name == name, cancellationToken);

        if (checkpoint is null)
        {
            checkpoint = new ProjectionCheckpoint { Name = name };
            _analyticsDb.ProjectionCheckpoints.Add(checkpoint);
        }

        var now = DateTime.UtcNow;
        checkpoint.IsInitialized = true;
        checkpoint.LastSuccessAt = now;
        checkpoint.LastError = null;
        checkpoint.UpdatedAt = now;

        await _analyticsDb.SaveChangesAsync(cancellationToken);
    }

    private async Task RecordErrorAsync(
        string name, Exception exception, CancellationToken cancellationToken)
    {
        try
        {
            var checkpoint = await _analyticsDb.ProjectionCheckpoints
                .FirstOrDefaultAsync(c => c.Name == name, cancellationToken);

            if (checkpoint is null)
            {
                checkpoint = new ProjectionCheckpoint { Name = name };
                _analyticsDb.ProjectionCheckpoints.Add(checkpoint);
            }

            checkpoint.IsInitialized = false;
            checkpoint.LastError =
                $"Rebuild failed at {DateTime.UtcNow:O}: {exception.Message}";
            checkpoint.UpdatedAt = DateTime.UtcNow;

            await _analyticsDb.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // Never mask the original failure with a bookkeeping failure.
            _logger.LogWarning(ex,
                "Failed to record the rebuild error for projection '{Projection}'.", name);
        }
    }

    private static List<string> Normalize(IReadOnlyCollection<string>? projections)
    {
        if (projections is null || projections.Count == 0)
        {
            return CanonicalOrder.ToList();
        }

        var requested = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var projection in projections)
        {
            if (string.IsNullOrWhiteSpace(projection))
            {
                continue;
            }

            var match = CanonicalOrder
                .FirstOrDefault(n => string.Equals(n, projection.Trim(), StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                throw new InvalidOperationException(
                    $"Невідома проєкція '{projection}'. Дозволені: {string.Join(", ", CanonicalOrder)}.");
            }

            requested.Add(match);
        }

        if (requested.Count == 0)
        {
            return CanonicalOrder.ToList();
        }

        return CanonicalOrder.Where(requested.Contains).ToList();
    }
}

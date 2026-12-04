using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Compares every analytics read model with its source schema and repairs the
/// differences through the projectors (Stage 22, Step 6). Sources are read
/// only - no business or ledger data is ever rewritten. Differences that cannot
/// be repaired are reported in <see cref="ReadModelReconciliationDto.Errors"/>.
/// </summary>
public interface IReadModelReconciliationService
{
    Task<ReadModelReconciliationDto> ReconcileAsync(CancellationToken cancellationToken = default);
}

public sealed class ReadModelReconciliationService(
    AnalyticsDbContext analyticsDb,
    CoreDbContext coreDb,
    InventoryDbContext inventoryDb,
    SalesDbContext salesDb,
    IReadModelProjector projector,
    ILogger<ReadModelReconciliationService> logger) : IReadModelReconciliationService
{
    private const int MaxErrors = 25;
    private const string MissingName = "—";
    private const int NoWarehouseId = 0;

    private readonly AnalyticsDbContext _analyticsDb = analyticsDb;
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly IReadModelProjector _projector = projector;
    private readonly ILogger<ReadModelReconciliationService> _logger = logger;

    public async Task<ReadModelReconciliationDto> ReconcileAsync(
        CancellationToken cancellationToken = default)
    {
        var checkedAt = DateTime.UtcNow;
        var projections = new List<ReadModelReconciliationItemDto>(ProjectionNames.All.Count);
        var errors = new List<string>();

        // Same dependency order as the rebuild: a repaired item/warehouse also
        // refreshes the denormalized snapshots the stock-level check reads.
        await ReconcileProjectionAsync(
            ProjectionNames.Items, ReconcileItemsAsync, projections, errors, cancellationToken);
        await ReconcileProjectionAsync(
            ProjectionNames.Warehouses, ReconcileWarehousesAsync, projections, errors, cancellationToken);
        await ReconcileProjectionAsync(
            ProjectionNames.StockLevels, ReconcileStockLevelsAsync, projections, errors, cancellationToken);
        await ReconcileProjectionAsync(
            ProjectionNames.StockMovements, ReconcileStockMovementsAsync, projections, errors, cancellationToken);
        await ReconcileProjectionAsync(
            ProjectionNames.Orders, ReconcileOrdersAsync, projections, errors, cancellationToken);

        var result = new ReadModelReconciliationDto
        {
            CheckedAt = checkedAt,
            SourceCount = projections.Sum(p => p.SourceCount),
            ReadModelCount = projections.Sum(p => p.ReadModelCount),
            Missing = projections.Sum(p => p.Missing),
            Repaired = projections.Sum(p => p.Repaired),
            Errors = errors,
            Projections = projections,
        };

        _logger.LogInformation(
            "Read-model reconcile: {Missing} key(s) needed repair, {Repaired} repaired, {Errors} error(s).",
            result.Missing, result.Repaired, errors.Count);

        return result;
    }

    private async Task ReconcileProjectionAsync(
        string name,
        Func<ReadModelReconciliationItemDto, List<string>, CancellationToken, Task> reconcile,
        List<ReadModelReconciliationItemDto> projections,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        var projection = new ReadModelReconciliationItemDto { Name = name };
        try
        {
            await reconcile(projection, errors, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AddError(errors, projection, ex.Message);
            _logger.LogError(ex, "Reconcile failed for projection '{Projection}'.", name);
        }

        projections.Add(projection);
    }

    private async Task ReconcileItemsAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        var source = await _coreDb.Items
            .AsNoTracking()
            .Select(i => new { i.Id, i.Code, i.Name, i.BasePrice })
            .ToListAsync(cancellationToken);
        var read = await _analyticsDb.ItemReadModels
            .AsNoTracking()
            .Select(r => new { r.ItemId, r.Code, r.Name, r.BasePrice })
            .ToListAsync(cancellationToken);

        FillCounts(result, source.Count, read.Count, source.Sum(i => i.BasePrice), read.Sum(r => r.BasePrice));
        result.MaxSourceId = source.Count == 0 ? null : source.Max(i => i.Id);
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(r => r.ItemId);

        var readById = read.ToDictionary(r => r.ItemId);
        var sourceIds = source.Select(i => i.Id).ToHashSet();

        var keys = source
            .Where(s => !readById.TryGetValue(s.Id, out var r)
                || r.Code != s.Code || r.Name != s.Name || r.BasePrice != s.BasePrice)
            .Select(s => s.Id)
            .Concat(read.Where(r => !sourceIds.Contains(r.ItemId)).Select(r => r.ItemId))
            .Distinct()
            .ToList();

        await RepairAsync(result, errors, keys, id => _projector.ProjectItemAsync(id), cancellationToken);
    }

    private async Task ReconcileWarehousesAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        var source = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Select(w => new { w.Id, w.Name, w.Location })
            .ToListAsync(cancellationToken);
        var read = await _analyticsDb.WarehouseReadModels
            .AsNoTracking()
            .Select(r => new { r.WarehouseId, r.Name, r.Location })
            .ToListAsync(cancellationToken);

        FillCounts(result, source.Count, read.Count, 0m, 0m);
        result.MaxSourceId = source.Count == 0 ? null : source.Max(w => w.Id);
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(r => r.WarehouseId);

        var readById = read.ToDictionary(r => r.WarehouseId);
        var sourceIds = source.Select(w => w.Id).ToHashSet();

        var keys = source
            .Where(s => !readById.TryGetValue(s.Id, out var r)
                || r.Name != s.Name || r.Location != s.Location)
            .Select(s => s.Id)
            .Concat(read.Where(r => !sourceIds.Contains(r.WarehouseId)).Select(r => r.WarehouseId))
            .Distinct()
            .ToList();

        await RepairAsync(result, errors, keys, id => _projector.ProjectWarehouseAsync(id), cancellationToken);
    }

    private async Task ReconcileStockLevelsAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        var source = await _inventoryDb.Stocks
            .AsNoTracking()
            .Select(s => new { s.WarehouseId, s.ItemId, s.Quantity })
            .ToListAsync(cancellationToken);
        var read = await _analyticsDb.StockLevelReadModels
            .AsNoTracking()
            .Select(r => new { r.WarehouseId, r.ItemId, r.Quantity })
            .ToListAsync(cancellationToken);

        FillCounts(result, source.Count, read.Count, source.Sum(s => s.Quantity), read.Sum(r => r.Quantity));

        var readByPair = read
            .GroupBy(r => (r.WarehouseId, r.ItemId))
            .ToDictionary(g => g.Key, g => g.First().Quantity);
        var sourcePairs = source
            .Select(s => (s.WarehouseId, s.ItemId))
            .ToHashSet();

        var keys = new List<(int WarehouseId, int ItemId)>();
        foreach (var s in source)
        {
            var pair = (s.WarehouseId, s.ItemId);
            if (!readByPair.TryGetValue(pair, out var quantity) || quantity != s.Quantity)
            {
                keys.Add(pair);
            }
        }

        keys.AddRange(read
            .Where(r => !sourcePairs.Contains((r.WarehouseId, r.ItemId)))
            .Select(r => (r.WarehouseId, r.ItemId)));

        result.Missing += keys.Count;
        foreach (var key in keys.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _projector.ProjectStockLevelAsync(key.WarehouseId, key.ItemId);
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"склад {key.WarehouseId}, товар {key.ItemId}: {ex.Message}");
                _logger.LogWarning(ex,
                    "Reconcile failed for stock level {WarehouseId}/{ItemId}.",
                    key.WarehouseId, key.ItemId);
            }
        }
    }

    private async Task ReconcileStockMovementsAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        // Drain whatever the checkpoint has not seen yet first, so the lag in
        // the status endpoint matches reality before comparing counts.
        await _projector.ProjectPendingMovementsAsync(cancellationToken);

        var source = await _inventoryDb.StockMovements
            .AsNoTracking()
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
        var read = await _analyticsDb.StockMovementReadModels
            .AsNoTracking()
            .Select(m => new
            {
                m.MovementId,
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

        FillCounts(result, source.Count, read.Count, source.Sum(m => m.Quantity), read.Sum(m => m.Quantity));
        result.MaxSourceId = source.Count == 0 ? null : source.Max(m => m.Id);
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(m => m.MovementId);

        var readById = read.ToDictionary(r => r.MovementId);
        var sourceIds = source.Select(m => m.Id).ToHashSet();

        var keys = source
            .Where(s => !readById.TryGetValue(s.Id, out var r)
                || r.Type != s.Type
                || r.Quantity != s.Quantity
                || r.CreatedBy != s.CreatedBy
                || r.CreatedAt != s.CreatedAt
                || r.ItemId != s.ItemId
                || r.SourceWarehouseId != s.SourceWarehouseId
                || r.TargetWarehouseId != s.TargetWarehouseId
                || r.Reference != s.Reference)
            .Select(s => s.Id)
            .Concat(read.Where(r => !sourceIds.Contains(r.MovementId)).Select(r => r.MovementId))
            .Distinct()
            .ToList();

        await RepairAsync(result, errors, keys, id => _projector.ProjectMovementAsync(id), cancellationToken);
    }

    private async Task ReconcileOrdersAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        var source = await _salesDb.Orders
            .AsNoTracking()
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
        var sourceItemCounts = await _salesDb.OrderItems
            .AsNoTracking()
            .GroupBy(i => i.OrderId)
            .Select(g => new { OrderId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.OrderId, g => g.Count, cancellationToken);

        var read = await _analyticsDb.OrderReadModels
            .AsNoTracking()
            .Select(o => new
            {
                o.OrderId,
                o.UserId,
                o.CustomerId,
                o.CustomerName,
                o.CustomerPhone,
                o.Status,
                o.WarehouseId,
                o.TotalAmount,
                o.ItemsCount,
                o.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        FillCounts(result, source.Count, read.Count, source.Sum(o => o.TotalAmount), read.Sum(o => o.TotalAmount));
        result.MaxSourceId = source.Count == 0 ? null : source.Max(o => o.Id);
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(o => o.OrderId);

        var readById = read.ToDictionary(r => r.OrderId);
        var sourceIds = source.Select(o => o.Id).ToHashSet();

        var keys = source
            .Where(s =>
            {
                sourceItemCounts.TryGetValue(s.Id, out var itemsCount);
                return !readById.TryGetValue(s.Id, out var r)
                    || r.UserId != s.UserId
                    || r.CustomerId != s.CustomerId
                    || r.CustomerName != Normalize(s.CustomerName)
                    || r.CustomerPhone != Normalize(s.CustomerPhone)
                    || r.Status != s.Status
                    || r.WarehouseId != (s.WarehouseId ?? NoWarehouseId)
                    || r.TotalAmount != s.TotalAmount
                    || r.ItemsCount != itemsCount;
            })
            .Select(s => s.Id)
            .Concat(read.Where(r => !sourceIds.Contains(r.OrderId)).Select(r => r.OrderId))
            .Distinct()
            .ToList();

        await RepairAsync(result, errors, keys, id => _projector.ProjectOrderAsync(id), cancellationToken);
    }

    private async Task RepairAsync(
        ReadModelReconciliationItemDto result,
        List<string> errors,
        IReadOnlyList<int> keys,
        Func<int, Task> repair,
        CancellationToken cancellationToken)
    {
        result.Missing += keys.Count;

        foreach (var key in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await repair(key);
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"id {key}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for {Projection} id {Key}.", result.Name, key);
            }
        }
    }

    private static void FillCounts(
        ReadModelReconciliationItemDto result,
        int sourceCount,
        int readModelCount,
        decimal sourceSum,
        decimal readModelSum)
    {
        result.SourceCount = sourceCount;
        result.ReadModelCount = readModelCount;
        result.SourceSum = sourceSum;
        result.ReadModelSum = readModelSum;
    }

    private static string Normalize(string value)
        => string.IsNullOrWhiteSpace(value) ? MissingName : value;

    private static void AddError(
        List<string> errors, ReadModelReconciliationItemDto result, string message)
    {
        result.Error ??= message;

        if (errors.Count < MaxErrors)
        {
            errors.Add($"{result.Name}: {message}");
        }
    }
}

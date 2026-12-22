using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Core.Exceptions;
using ERP.Core.Messaging;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Compares every analytics read model with the Stage 23 integration event
/// journal and repairs the differences through the payload projectors (Stage
/// 22, Step 6; rewritten by Stage 31 Крок 3). The journal is read through
/// <see cref="IIntegrationEventJournal"/> — no source schema is touched and no
/// business or ledger data is ever rewritten. For every natural key the latest
/// journal fact is the expected state; a read row that is missing or stale is
/// re-projected from that fact. Read rows whose key has no journal fact at all
/// (published before the contract era, or outside the retention window) are
/// unverifiable and left alone. Rows whose payload cannot be decoded, or whose
/// fact is insufficient (pre-Крок-3 quantity, unknown status/type string), are
/// logged and skipped (ADR 0004 §4). Differences that cannot be repaired are
/// reported in <see cref="ReadModelReconciliationDto.Errors"/>. Runs are
/// serialized with rebuilds by <see cref="ReadModelRebuildGate"/> (an overlap
/// is a 409, not a PK collision).
/// </summary>
public interface IReadModelReconciliationService
{
    Task<ReadModelReconciliationDto> ReconcileAsync(CancellationToken cancellationToken = default);
}

public sealed class ReadModelReconciliationService(
    AnalyticsDbContext analyticsDb,
    IIntegrationEventJournal journal,
    IReadModelProjector projector,
    IOptions<AnalyticsOptions> options,
    ReadModelRebuildGate gate,
    ILogger<ReadModelReconciliationService> logger) : IReadModelReconciliationService
{
    private const int MaxErrors = 25;
    private const string MissingName = "—";

    private readonly AnalyticsDbContext _analyticsDb = analyticsDb;
    private readonly IIntegrationEventJournal _journal = journal;
    private readonly IReadModelProjector _projector = projector;
    private readonly IOptions<AnalyticsOptions> _options = options;
    private readonly ReadModelRebuildGate _gate = gate;
    private readonly ILogger<ReadModelReconciliationService> _logger = logger;

    private int BatchSize => Math.Max(_options.Value.RebuildBatchSize, 1);

    public async Task<ReadModelReconciliationDto> ReconcileAsync(
        CancellationToken cancellationToken = default)
    {
        // Serialize with rebuilds (and other reconciles) on the shared gate:
        // the compare/repair paths and a rebuild's delete/replay interleave on
        // the same keys, and two concurrent FirstOrDefault→Add projector paths
        // for one key can collide on the read-model primary key.
        if (!_gate.TryEnter())
        {
            throw new OperationInProgressException(
                "Перебудова/реконсиляція read-моделей уже виконується. Спробуйте пізніше.");
        }

        try
        {
            return await ReconcileCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Exit();
        }
    }

    private async Task<ReadModelReconciliationDto> ReconcileCoreAsync(
        CancellationToken cancellationToken)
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
            JournalCount = projections.Sum(p => p.JournalCount),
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
        // Latest journal fact per item.
        var latest = new Dictionary<int, ItemChangedIntegrationEvent>();
        var scanned = 0;
        DateTime? maxOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.ItemTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    scanned++;
                    maxOccurredAt = row.OccurredAt;

                    var payload = JournalPayloadReader.Read<ItemChangedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    latest[payload.ItemId] = payload;
                }
            },
            cancellationToken);

        var read = await _analyticsDb.ItemReadModels
            .AsNoTracking()
            .Select(r => new { r.ItemId, r.Code, r.Name, r.BasePrice })
            .ToListAsync(cancellationToken);

        FillCounts(result, scanned, read.Count,
            latest.Values.Sum(i => i.BasePrice), read.Sum(r => r.BasePrice));
        result.MaxJournalOccurredAt = maxOccurredAt;
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(r => r.ItemId);

        var readById = read.ToDictionary(r => r.ItemId);

        var keys = new List<int>();
        foreach (var (itemId, fact) in latest)
        {
            if (!readById.TryGetValue(itemId, out var row)
                || row.Code != fact.Code
                || row.Name != fact.Name
                || row.BasePrice != fact.BasePrice)
            {
                keys.Add(itemId);
            }
        }
        // Read rows without a journal fact are unverifiable: left alone.

        result.Missing += keys.Count;
        foreach (var itemId in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _projector.ProjectItemAsync(ContractProjectionMapper.ToItemData(latest[itemId]));
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"товар {itemId}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for item {ItemId}.", itemId);
            }
        }
    }

    private async Task ReconcileWarehousesAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        var latest = new Dictionary<int, WarehouseChangedIntegrationEvent>();
        var scanned = 0;
        DateTime? maxOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.WarehouseTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    scanned++;
                    maxOccurredAt = row.OccurredAt;

                    var payload = JournalPayloadReader.Read<WarehouseChangedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    latest[payload.WarehouseId] = payload;
                }
            },
            cancellationToken);

        var read = await _analyticsDb.WarehouseReadModels
            .AsNoTracking()
            .Select(r => new { r.WarehouseId, r.Name, r.Location })
            .ToListAsync(cancellationToken);

        FillCounts(result, scanned, read.Count, 0m, 0m);
        result.MaxJournalOccurredAt = maxOccurredAt;
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(r => r.WarehouseId);

        var readById = read.ToDictionary(r => r.WarehouseId);

        var keys = new List<int>();
        foreach (var (warehouseId, fact) in latest)
        {
            if (fact.ChangeType == WarehouseChangeType.Deleted)
            {
                // The expected state is "absent": any surviving read row is stale.
                if (readById.ContainsKey(warehouseId))
                {
                    keys.Add(warehouseId);
                }
            }
            else if (!readById.TryGetValue(warehouseId, out var row)
                || row.Name != fact.Name
                || row.Location != fact.Location)
            {
                keys.Add(warehouseId);
            }
        }

        result.Missing += keys.Count;
        foreach (var warehouseId in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // The mapper carries the Deleted flag, so a stale row of a
                // deleted warehouse is removed by the same repair call.
                await _projector.ProjectWarehouseAsync(
                    ContractProjectionMapper.ToWarehouseData(latest[warehouseId]));
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"склад {warehouseId}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for warehouse {WarehouseId}.", warehouseId);
            }
        }
    }

    private async Task ReconcileStockLevelsAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        // Latest journal fact per (warehouse, item) pair that carries a
        // quantity. Pre-Крок-3 rows (null quantity) never overwrite a known
        // fact and cannot be projected on their own.
        var latest = new Dictionary<(int WarehouseId, int ItemId), StockLevelChangedIntegrationEvent>();
        var scanned = 0;
        DateTime? maxOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.StockLevelTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    scanned++;
                    maxOccurredAt = row.OccurredAt;

                    var payload = JournalPayloadReader.Read<StockLevelChangedIntegrationEvent>(row, _logger);
                    if (payload?.Quantity is null)
                    {
                        continue;
                    }

                    latest[(payload.WarehouseId, payload.ItemId)] = payload;
                }
            },
            cancellationToken);

        var read = await _analyticsDb.StockLevelReadModels
            .AsNoTracking()
            .Select(r => new { r.WarehouseId, r.ItemId, r.Quantity })
            .ToListAsync(cancellationToken);

        FillCounts(result, scanned, read.Count,
            latest.Values.Sum(s => (decimal)s.Quantity!.Value), read.Sum(r => (decimal)r.Quantity));
        result.MaxJournalOccurredAt = maxOccurredAt;

        var readByPair = read
            .GroupBy(r => (r.WarehouseId, r.ItemId))
            .ToDictionary(g => g.Key, g => g.First().Quantity);

        var keys = new List<(int WarehouseId, int ItemId)>();
        foreach (var (pair, fact) in latest)
        {
            if (!readByPair.TryGetValue(pair, out var quantity) || quantity != fact.Quantity!.Value)
            {
                keys.Add(pair);
            }
        }

        result.Missing += keys.Count;
        foreach (var pair in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await _projector.ProjectStockLevelAsync(new StockLevelProjectionData(
                    pair.WarehouseId, pair.ItemId, latest[pair].Quantity!.Value));
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result,
                    $"склад {pair.WarehouseId}, товар {pair.ItemId}: {ex.Message}");
                _logger.LogWarning(ex,
                    "Reconcile failed for stock level {WarehouseId}/{ItemId}.",
                    pair.WarehouseId, pair.ItemId);
            }
        }
    }

    private async Task ReconcileStockMovementsAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        // Latest journal fact per movement. Only rows with a parseable Type
        // string can be projected; the rest are skipped (ADR 0004 §4).
        var latest = new Dictionary<int, StockMovementRecordedIntegrationEvent>();
        var scanned = 0;
        DateTime? maxOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.StockMovementTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    scanned++;
                    maxOccurredAt = row.OccurredAt;

                    var payload = JournalPayloadReader.Read<StockMovementRecordedIntegrationEvent>(row, _logger);
                    if (payload is null
                        || !ContractProjectionMapper.TryParseMovementType(payload.Type, out _))
                    {
                        continue;
                    }

                    latest[payload.MovementId] = payload;
                }
            },
            cancellationToken);

        // Compare only the fields the projector writes on an update: the
        // item/warehouse name snapshots are kept as first projected (the
        // read-model snapshot policy), so their drift is not a defect.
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

        FillCounts(result, scanned, read.Count,
            latest.Values.Sum(m => (decimal)m.Quantity), read.Sum(m => (decimal)m.Quantity));
        result.MaxJournalOccurredAt = maxOccurredAt;
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(m => m.MovementId);

        var readById = read.ToDictionary(r => r.MovementId);

        var keys = new List<int>();
        foreach (var (movementId, fact) in latest)
        {
            ContractProjectionMapper.TryParseMovementType(fact.Type, out var factType);

            // CreatedAt is deliberately not compared: it is immutable per
            // movement (an append-only fact), and the journal payload carries
            // the pre-storage DateTime.UtcNow value (100ns ticks) while the
            // read model holds the PostgreSQL timestamptz value (microseconds)
            // — an exact comparison would flag every row. The repair rewrites
            // the whole row, CreatedAt included, when another field drifts.
            if (!readById.TryGetValue(movementId, out var row)
                || row.Type != factType
                || row.Quantity != fact.Quantity
                || row.CreatedBy != fact.CreatedBy
                || row.ItemId != fact.ItemId
                || row.SourceWarehouseId != fact.SourceWarehouseId
                || row.TargetWarehouseId != fact.TargetWarehouseId
                || row.Reference != fact.Reference)
            {
                keys.Add(movementId);
            }
        }

        result.Missing += keys.Count;
        foreach (var movementId in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var data = ContractProjectionMapper.ToMovementData(latest[movementId]);
                if (data is not null)
                {
                    await _projector.ProjectMovementAsync(data, cancellationToken);
                    result.Repaired++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"рух {movementId}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for movement {MovementId}.", movementId);
            }
        }
    }

    private async Task ReconcileOrdersAsync(
        ReadModelReconciliationItemDto result, List<string> errors, CancellationToken cancellationToken)
    {
        // Expected state per order, merged from one interleaved journal pass:
        // the OrderCommitted fact carries the row fields, the latest status
        // fact carries the terminal status.
        var committed = new Dictionary<int, OrderCommittedIntegrationEvent>();
        var finalStatus = new Dictionary<int, Entities.OrderStatus>();
        var scanned = 0;
        DateTime? maxOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.OrderTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    scanned++;
                    maxOccurredAt = row.OccurredAt;

                    // if/else chain, not switch: the type names are
                    // typeof(...).FullName (static readonly, not const).
                    if (row.Type == ContractProjectionMapper.OrderCommittedTypeName)
                    {
                        var payload = JournalPayloadReader.Read<OrderCommittedIntegrationEvent>(row, _logger);
                        if (payload is null)
                        {
                            continue;
                        }

                        committed[payload.OrderId] = payload;
                    }
                    else if (row.Type == ContractProjectionMapper.OrderStatusChangedTypeName)
                    {
                        var payload = JournalPayloadReader.Read<OrderStatusChangedIntegrationEvent>(row, _logger);
                        if (payload is null
                            || !ContractProjectionMapper.TryParseOrderStatus(payload.NewStatus, out var status))
                        {
                            continue;
                        }

                        finalStatus[payload.OrderId] = status;
                    }
                    else if (row.Type == ContractProjectionMapper.OrderCancelledTypeName)
                    {
                        var payload = JournalPayloadReader.Read<OrderCancelledIntegrationEvent>(row, _logger);
                        if (payload is null)
                        {
                            continue;
                        }

                        finalStatus[payload.OrderId] = Entities.OrderStatus.Cancelled;
                    }
                }
            },
            cancellationToken);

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
            })
            .ToListAsync(cancellationToken);

        FillCounts(result, scanned, read.Count,
            committed.Values.Sum(o => o.TotalAmount), read.Sum(o => o.TotalAmount));
        result.MaxJournalOccurredAt = maxOccurredAt;
        result.MaxReadModelId = read.Count == 0 ? null : read.Max(o => o.OrderId);

        var readById = read.ToDictionary(r => r.OrderId);

        var keys = new List<int>();
        foreach (var (orderId, fact) in committed)
        {
            // CreatedAt is deliberately not compared: the projector keeps the
            // first-projected value (a redelivered commit must not move it).
            if (!readById.TryGetValue(orderId, out var row)
                || row.UserId != fact.UserId
                || row.CustomerId != fact.CustomerId
                || row.CustomerName != Normalize(fact.CustomerName)
                || row.CustomerPhone != Normalize(fact.CustomerPhone)
                || row.WarehouseId != fact.WarehouseId
                || row.TotalAmount != fact.TotalAmount
                || row.ItemsCount != fact.Items.Count)
            {
                keys.Add(orderId);
                continue;
            }

            // The status is compared only when a transition fact exists: an
            // order whose status changed before the contract era has an
            // unverifiable status, and "fixing" it to Pending would regress a
            // correctly projected row.
            if (finalStatus.TryGetValue(orderId, out var expectedStatus)
                && row.Status != expectedStatus)
            {
                keys.Add(orderId);
            }
        }

        result.Missing += keys.Count;
        foreach (var orderId in keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var fact = committed[orderId];
                await _projector.ProjectOrderAsync(ContractProjectionMapper.ToOrderData(fact));

                // The commit projection never overwrites the status (a
                // redelivery must not regress it); the terminal status is
                // applied separately when the journal proves it.
                if (finalStatus.TryGetValue(orderId, out var expectedStatus)
                    && (!readById.TryGetValue(orderId, out var existing)
                        || existing.Status != expectedStatus))
                {
                    await _projector.ProjectOrderStatusAsync(
                        new OrderStatusProjectionData(orderId, expectedStatus));
                }

                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"замовлення {orderId}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for order {OrderId}.", orderId);
            }
        }

        // Transition facts without a commit fact (e.g. the commit row was
        // removed by admin outbox cleanup while the transition survived):
        // the row itself cannot be reconstructed from the journal alone, but
        // an existing read row's status can still be repaired from the
        // transition. A transition-only order with no read row is left
        // alone — the journal simply lacks the history to rebuild it.
        foreach (var (orderId, expectedStatus) in finalStatus)
        {
            if (committed.ContainsKey(orderId)
                || !readById.TryGetValue(orderId, out var row)
                || row.Status == expectedStatus)
            {
                continue;
            }

            result.Missing++;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await _projector.ProjectOrderStatusAsync(
                    new OrderStatusProjectionData(orderId, expectedStatus));
                result.Repaired++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AddError(errors, result, $"замовлення {orderId}: {ex.Message}");
                _logger.LogWarning(ex, "Reconcile failed for order {OrderId}.", orderId);
            }
        }
    }

    private static void FillCounts(
        ReadModelReconciliationItemDto result,
        int journalCount,
        int readModelCount,
        decimal journalSum,
        decimal readModelSum)
    {
        result.JournalCount = journalCount;
        result.ReadModelCount = readModelCount;
        result.JournalSum = journalSum;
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

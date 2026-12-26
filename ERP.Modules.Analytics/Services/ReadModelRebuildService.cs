using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Core.Exceptions;
using ERP.Core.Messaging;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Rebuilds the analytics read models by replaying the Stage 23 integration
/// event journal (Stage 22, Step 6; rewritten by Stage 31 Крок 3). The journal
/// (<c>core."OutboxMessages"</c>, read through <see cref="IIntegrationEventJournal"/>)
/// is the durable history of every published fact, so the rebuild needs no
/// source schema: each projection replays its own contract types in dependency
/// order and upserts through the payload projectors. Rows whose payload cannot
/// be decoded, or whose fact is insufficient (a pre-Крок-3 stock-level row
/// without a quantity, an unknown status/type string), are logged and skipped
/// (ADR 0004 §4 — visible, never silent). The analytics schema is the only
/// thing written. Runs are serialized by <see cref="ReadModelRebuildGate"/>.
/// <para>
/// Contract-era horizon: every replay filter matches contract CLR type names
/// only, while the journal also carries legacy MediatR-format rows (published
/// before Stage 30 Крок 6) that the filters never match. A rebuild on a
/// database with pre-contract-era history therefore reproduces contract-era
/// facts only: read-model rows whose sole history is legacy-era are deleted
/// and not recreated. Stock levels are the visible exception — a pre-Крок-3
/// contract row without a quantity is skipped and counted in the log. The
/// non-destructive counterpart is reconcile: rows without a verifiable
/// journal fact are left alone, never deleted.
/// </para>
/// <para>
/// Journal caveat: the Admin cleanup (<c>DELETE /api/core/outbox/processed</c>)
/// deletes processed rows, so a replay can never see history past the last
/// cleanup cutoff — deployments that rely on journal replay keep the default
/// (no automatic cleanup).
/// </para>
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
    IIntegrationEventJournal journal,
    IReadModelProjector projector,
    IOptions<AnalyticsOptions> options,
    ReadModelRebuildGate gate,
    ILogger<ReadModelRebuildService> logger) : IReadModelRebuildService
{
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
    private readonly IIntegrationEventJournal _journal = journal;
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
                    var (rows, journalCount) = name switch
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
                        JournalCount = journalCount,
                    });

                    _logger.LogInformation(
                        "Rebuilt read-model projection '{Projection}' from the journal: {Rows} row(s), {JournalCount} fact(s) replayed.",
                        name,
                        rows,
                        journalCount);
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

    private async Task<(int Rows, int JournalCount)> RebuildItemsAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.ItemReadModels.ExecuteDeleteAsync(cancellationToken);

        var projected = 0;
        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.ItemTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    var payload = JournalPayloadReader.Read<ItemChangedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    await _projector.ProjectItemAsync(ContractProjectionMapper.ToItemData(payload));
                    projected++;
                }
            },
            cancellationToken);

        var rows = await _analyticsDb.ItemReadModels.CountAsync(cancellationToken);
        return (rows, projected);
    }

    private async Task<(int Rows, int JournalCount)> RebuildWarehousesAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.WarehouseReadModels.ExecuteDeleteAsync(cancellationToken);

        var projected = 0;
        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.WarehouseTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    var payload = JournalPayloadReader.Read<WarehouseChangedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    await _projector.ProjectWarehouseAsync(ContractProjectionMapper.ToWarehouseData(payload));
                    projected++;
                }
            },
            cancellationToken);

        var rows = await _analyticsDb.WarehouseReadModels.CountAsync(cancellationToken);
        return (rows, projected);
    }

    private async Task<(int Rows, int JournalCount)> RebuildStockLevelsAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.StockLevelReadModels.ExecuteDeleteAsync(cancellationToken);

        var projected = 0;
        var skipped = 0;
        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.StockLevelTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    var payload = JournalPayloadReader.Read<StockLevelChangedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    // A pre-Крок-3 row carries no quantity: applying it would
                    // invent a level, so it is skipped and counted in the log
                    // below. Reconcile cannot repair the pair either (its only
                    // journal facts are unverifiable) — the pair reappears only
                    // after a fresh adjust/receipt publishes a quantity fact.
                    var data = ContractProjectionMapper.ToStockLevelData(payload);
                    if (data is null)
                    {
                        skipped++;
                        continue;
                    }

                    await _projector.ProjectStockLevelAsync(data);
                    projected++;
                }
            },
            cancellationToken);

        if (skipped > 0)
        {
            _logger.LogInformation(
                "Stock-level rebuild skipped {Skipped} legacy journal row(s) published without a quantity.",
                skipped);
        }

        var rows = await _analyticsDb.StockLevelReadModels.CountAsync(cancellationToken);
        return (rows, projected);
    }

    private async Task<(int Rows, int JournalCount)> RebuildStockMovementsAsync(
        CancellationToken cancellationToken)
    {
        // The delete and the replay are separate steps by design: the safety-net
        // sweep may re-insert rows between them, but every projector upsert is
        // idempotent by MovementId and serialized by the movement gate, so the
        // replay always converges to the full journal.
        await _analyticsDb.StockMovementReadModels.ExecuteDeleteAsync(cancellationToken);

        var projected = 0;
        var maxMovementId = 0;
        DateTime? lastOccurredAt = null;

        await JournalReplayer.ReplayAsync(
            _journal, ContractProjectionMapper.StockMovementTypes, BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    var payload = JournalPayloadReader.Read<StockMovementRecordedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    var data = ContractProjectionMapper.ToMovementData(payload);
                    if (data is null)
                    {
                        continue;
                    }

                    await _projector.ProjectMovementAsync(data, token);
                    projected++;

                    if (data.MovementId > maxMovementId)
                    {
                        maxMovementId = data.MovementId;
                    }

                    lastOccurredAt = row.OccurredAt;
                }
            },
            cancellationToken);

        // The checkpoint doubles as the safety-net sweep watermark:
        // LastSourceAt is the newest replayed journal moment, LastSourceId the
        // highest movement id seen (informational — the sweep keys on the
        // timestamp). Only advanced when the replay actually projected facts;
        // an empty journal leaves the previous watermark untouched.
        if (projected > 0)
        {
            var checkpoint = await GetOrCreateCheckpointAsync(cancellationToken);
            checkpoint.LastSourceId = maxMovementId;
            checkpoint.LastSourceAt = lastOccurredAt;
            await _analyticsDb.SaveChangesAsync(cancellationToken);
        }

        var rows = await _analyticsDb.StockMovementReadModels.CountAsync(cancellationToken);
        return (rows, projected);
    }

    private async Task<(int Rows, int JournalCount)> RebuildOrdersAsync(
        CancellationToken cancellationToken)
    {
        await _analyticsDb.OrderReadModels.ExecuteDeleteAsync(cancellationToken);

        var projected = 0;

        // Two passes, not one interleaved pass: the journal orders rows by
        // (OccurredAt, Guid Id) and the Guid is NOT monotonic, so a transition
        // created in the same millisecond as its OrderCommitted can sort
        // BEFORE it — a status fact applied to a not-yet-projected row is a
        // no-op (ProjectOrderStatusAsync) and the row would stay Pending
        // forever. Replaying every commit first and the transitions after
        // makes the dependency order true by construction. Within the
        // transitions pass, same-millisecond ties remain ambiguous (the
        // journal cannot tell which transition was real-final) — reconcile is
        // the repair path for those.
        await JournalReplayer.ReplayAsync(
            _journal,
            [ContractProjectionMapper.OrderCommittedTypeName],
            BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    var payload = JournalPayloadReader.Read<OrderCommittedIntegrationEvent>(row, _logger);
                    if (payload is null)
                    {
                        continue;
                    }

                    await _projector.ProjectOrderAsync(ContractProjectionMapper.ToOrderData(payload));
                    projected++;
                }
            },
            cancellationToken);

        await JournalReplayer.ReplayAsync(
            _journal,
            [
                ContractProjectionMapper.OrderStatusChangedTypeName,
                ContractProjectionMapper.OrderCancelledTypeName,
            ],
            BatchSize,
            async (page, token) =>
            {
                foreach (var row in page)
                {
                    // if/else chain, not switch: the type names are
                    // typeof(...).FullName (static readonly, not const).
                    if (row.Type == ContractProjectionMapper.OrderStatusChangedTypeName)
                    {
                        var payload = JournalPayloadReader.Read<OrderStatusChangedIntegrationEvent>(row, _logger);
                        if (payload is null)
                        {
                            continue;
                        }

                        var data = ContractProjectionMapper.ToOrderStatusData(payload);
                        if (data is null)
                        {
                            continue;
                        }

                        await _projector.ProjectOrderStatusAsync(data);
                        projected++;
                    }
                    else
                    {
                        var payload = JournalPayloadReader.Read<OrderCancelledIntegrationEvent>(row, _logger);
                        if (payload is null)
                        {
                            continue;
                        }

                        await _projector.ProjectOrderStatusAsync(
                            ContractProjectionMapper.ToOrderCancelledData(payload));
                        projected++;
                    }
                }
            },
            cancellationToken);

        var rows = await _analyticsDb.OrderReadModels.CountAsync(cancellationToken);
        return (rows, projected);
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

using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Read-model diagnostics (Stage 22, Step 6): row counts, checkpoint state and
/// the unprojected movement lag for every projection. This is the only read
/// service that touches a source context - the lag is defined against the
/// append-only <c>inventory.StockMovements</c> journal. Stage 23 adds the outbox
/// backlog, because the projections are driven by the events queued there.
/// </summary>
public sealed class ReadModelStatusService(
    AnalyticsDbContext db,
    InventoryDbContext inventoryDb,
    CoreDbContext coreDb)
{
    private readonly AnalyticsDbContext _db = db;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly CoreDbContext _coreDb = coreDb;

    public async Task<ReadModelStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var checkpoints = await _db.ProjectionCheckpoints
            .AsNoTracking()
            .ToDictionaryAsync(c => c.Name, cancellationToken);

        var maxSourceMovementId = await _inventoryDb.StockMovements
            .MaxAsync(m => (int?)m.Id, cancellationToken) ?? 0;

        var outbox = new OutboxBacklogDto
        {
            Pending = await _coreDb.OutboxMessages
                .CountAsync(m => m.ProcessedAt == null && m.Retries < m.MaxRetries, cancellationToken),
            Failed = await _coreDb.OutboxMessages
                .CountAsync(m => m.ProcessedAt == null && m.Retries >= m.MaxRetries, cancellationToken),
            LastProcessedAt = await _coreDb.OutboxMessages
                .Where(m => m.ProcessedAt != null)
                .MaxAsync(m => m.ProcessedAt, cancellationToken),
        };

        var counts = new Dictionary<string, int>
        {
            [ProjectionNames.Items] = await _db.ItemReadModels.CountAsync(cancellationToken),
            [ProjectionNames.Warehouses] = await _db.WarehouseReadModels.CountAsync(cancellationToken),
            [ProjectionNames.StockLevels] = await _db.StockLevelReadModels.CountAsync(cancellationToken),
            [ProjectionNames.StockMovements] = await _db.StockMovementReadModels.CountAsync(cancellationToken),
            [ProjectionNames.Orders] = await _db.OrderReadModels.CountAsync(cancellationToken),
        };

        var projections = new List<ProjectionStatusDto>(ProjectionNames.All.Count);
        foreach (var name in ProjectionNames.All)
        {
            checkpoints.TryGetValue(name, out var checkpoint);

            projections.Add(new ProjectionStatusDto
            {
                Name = name,
                Count = counts[name],
                IsInitialized = checkpoint?.IsInitialized ?? false,
                IsHealthy = checkpoint?.IsInitialized == true
                    && string.IsNullOrWhiteSpace(checkpoint.LastError),
                LastSuccessAt = checkpoint?.LastSuccessAt,
                LastError = checkpoint?.LastError,
                Lag = name == ProjectionNames.StockMovements
                    ? Math.Max(0, maxSourceMovementId - (checkpoint?.LastSourceId ?? 0))
                    : null,
            });
        }

        return new ReadModelStatusDto
        {
            CheckedAt = DateTime.UtcNow,
            Projections = projections,
            Outbox = outbox,
        };
    }
}

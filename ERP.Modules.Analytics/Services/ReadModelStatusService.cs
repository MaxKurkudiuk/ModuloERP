using ERP.Core.Messaging;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Services;

/// <summary>
/// Read-model diagnostics (Stage 22, Step 6): row counts, checkpoint state and
/// the journal delivery backlog. Since Stage 31 Крок 3 this service touches no
/// source schema — the backlog comes from <see cref="IIntegrationEventJournal"/>
/// (the Stage 23 journal the projections are driven by), and a growing queue
/// there explains a lagging read model.
/// </summary>
public sealed class ReadModelStatusService(
    AnalyticsDbContext db,
    IIntegrationEventJournal journal)
{
    private readonly AnalyticsDbContext _db = db;
    private readonly IIntegrationEventJournal _journal = journal;

    public async Task<ReadModelStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var checkpoints = await _db.ProjectionCheckpoints
            .AsNoTracking()
            .ToDictionaryAsync(c => c.Name, cancellationToken);

        var backlog = await _journal.GetBacklogStatsAsync(cancellationToken);

        var outbox = new OutboxBacklogDto
        {
            Pending = backlog.Pending,
            Failed = backlog.Failed,
            LastProcessedAt = backlog.LastProcessedAt,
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

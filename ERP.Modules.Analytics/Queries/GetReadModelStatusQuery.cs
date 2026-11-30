using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Inventory.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Read-model diagnostics (Stage 22, Step 5): row counts, checkpoint state and
/// the unprojected movement lag for every projection. This is the only query
/// that reads a source context - the lag is defined against the append-only
/// <c>inventory.StockMovements</c> journal.
/// </summary>
public sealed record GetReadModelStatusQuery : IQuery<ReadModelStatusDto>;

public sealed class GetReadModelStatusQueryHandler(AnalyticsDbContext db, InventoryDbContext inventoryDb)
    : IRequestHandler<GetReadModelStatusQuery, ReadModelStatusDto>
{
    public async Task<ReadModelStatusDto> Handle(
        GetReadModelStatusQuery request, CancellationToken cancellationToken)
    {
        var checkpoints = await db.ProjectionCheckpoints
            .AsNoTracking()
            .ToDictionaryAsync(c => c.Name, cancellationToken);

        var maxSourceMovementId = await inventoryDb.StockMovements
            .MaxAsync(m => (int?)m.Id, cancellationToken) ?? 0;

        var counts = new Dictionary<string, int>
        {
            [ProjectionNames.Items] = await db.ItemReadModels.CountAsync(cancellationToken),
            [ProjectionNames.Warehouses] = await db.WarehouseReadModels.CountAsync(cancellationToken),
            [ProjectionNames.StockLevels] = await db.StockLevelReadModels.CountAsync(cancellationToken),
            [ProjectionNames.StockMovements] = await db.StockMovementReadModels.CountAsync(cancellationToken),
            [ProjectionNames.Orders] = await db.OrderReadModels.CountAsync(cancellationToken),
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
        };
    }
}

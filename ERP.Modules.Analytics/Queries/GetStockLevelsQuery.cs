using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Inventory.DTOs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Stock rows for one warehouse, read from <c>StockLevelReadModels</c>
/// (Stage 22, Step 5). Same <see cref="StockDto"/> shape as the retired
/// Inventory read method; <c>Id</c> is the read-model row id (an opaque key -
/// no caller derives behaviour from it).
/// </summary>
public sealed record GetStockLevelsQuery(int WarehouseId) : IQuery<IReadOnlyList<StockDto>>;

public sealed class GetStockLevelsQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetStockLevelsQuery, IReadOnlyList<StockDto>>
{
    public async Task<IReadOnlyList<StockDto>> Handle(
        GetStockLevelsQuery request, CancellationToken cancellationToken)
    {
        // The warehouse read model is the 404 gate: an unknown warehouse must
        // not silently return an empty list. Eventual consistency means a
        // warehouse created a moment ago can still 404 until it is projected.
        var exists = await db.WarehouseReadModels
            .AsNoTracking()
            .AnyAsync(w => w.WarehouseId == request.WarehouseId, cancellationToken);

        if (!exists)
        {
            throw new KeyNotFoundException($"Склад з Id={request.WarehouseId} не знайдено.");
        }

        return await db.StockLevelReadModels
            .AsNoTracking()
            .Where(s => s.WarehouseId == request.WarehouseId)
            .OrderBy(s => s.Id)
            .Select(s => new StockDto
            {
                Id = s.Id,
                WarehouseName = s.WarehouseName,
                ItemId = s.ItemId,
                ItemName = s.ItemName,
                ItemCode = s.ItemCode,
                Quantity = s.Quantity,
            })
            .ToListAsync(cancellationToken);
    }
}

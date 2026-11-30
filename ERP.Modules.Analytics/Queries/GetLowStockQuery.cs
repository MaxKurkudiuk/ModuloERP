using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Operational warnings: the thinnest stock rows, read from
/// <c>StockLevelReadModels</c> (Stage 22, Step 5). Item/warehouse names are
/// denormalized snapshots, so no cross-schema join is needed.
/// </summary>
public sealed record GetLowStockQuery(int Threshold = 5) : IQuery<IReadOnlyList<LowStockItemDto>>;

public sealed class GetLowStockQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetLowStockQuery, IReadOnlyList<LowStockItemDto>>
{
    public async Task<IReadOnlyList<LowStockItemDto>> Handle(
        GetLowStockQuery request, CancellationToken cancellationToken)
        => await db.StockLevelReadModels
            .AsNoTracking()
            .Where(s => s.Quantity <= request.Threshold)
            .OrderBy(s => s.Quantity)
            .ThenBy(s => s.Id)
            .Select(s => new LowStockItemDto
            {
                ItemId = s.ItemId,
                ItemCode = s.ItemCode,
                ItemName = s.ItemName,
                WarehouseId = s.WarehouseId,
                WarehouseName = s.WarehouseName,
                Quantity = s.Quantity,
            })
            .ToListAsync(cancellationToken);
}

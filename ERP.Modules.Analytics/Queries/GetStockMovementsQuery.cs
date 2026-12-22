using ERP.Core.CQRS;
using ERP.Core.DTOs;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Paged stock-movement journal, read from <c>StockMovementReadModels</c>
/// (Stage 22, Step 5). Filters, ordering and paging are translated to SQL;
/// <c>Id</c> maps to the source movement id (<c>MovementId</c>), so the
/// contract is unchanged from the retired Inventory read method. Since
/// Stage 31 Крок 3 the filter/result/paging types are the Analytics-owned
/// mirrors (identical JSON and query-string binding).
/// </summary>
public sealed record GetStockMovementsQuery(StockMovementQuery Filter)
    : IQuery<PagedResult<StockMovementDto>>;

public sealed class GetStockMovementsQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetStockMovementsQuery, PagedResult<StockMovementDto>>
{
    public async Task<PagedResult<StockMovementDto>> Handle(
        GetStockMovementsQuery request, CancellationToken cancellationToken)
    {
        var filter = request.Filter;
        var page = filter.Page < 1 ? 1 : filter.Page;
        var pageSize = Math.Clamp(filter.PageSize, 1, 100);

        var filtered = db.StockMovementReadModels.AsNoTracking().AsQueryable();

        if (filter.WarehouseId.HasValue)
        {
            var warehouseId = filter.WarehouseId.Value;
            // A transfer belongs to both sides' history.
            filtered = filtered.Where(m =>
                m.SourceWarehouseId == warehouseId || m.TargetWarehouseId == warehouseId);
        }

        if (filter.Type.HasValue)
        {
            filtered = filtered.Where(m => m.Type == filter.Type.Value);
        }

        if (filter.FromDate.HasValue)
        {
            filtered = filtered.Where(m => m.CreatedAt >= EnsureUtc(filter.FromDate.Value));
        }

        if (filter.ToDate.HasValue)
        {
            filtered = filtered.Where(m => m.CreatedAt <= EnsureUtc(filter.ToDate.Value));
        }

        var total = await filtered.CountAsync(cancellationToken);

        var rows = await filtered
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.MovementId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new StockMovementDto
            {
                Id = m.MovementId,
                Type = m.Type,
                Quantity = m.Quantity,
                CreatedBy = m.CreatedBy,
                CreatedAt = m.CreatedAt,
                ItemId = m.ItemId,
                ItemCode = m.ItemCode,
                ItemName = m.ItemName,
                SourceWarehouseId = m.SourceWarehouseId,
                SourceWarehouseName = m.SourceWarehouseName,
                TargetWarehouseId = m.TargetWarehouseId,
                TargetWarehouseName = m.TargetWarehouseName,
                Reference = m.Reference,
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<StockMovementDto>
        {
            Items = rows,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    // The frontend date picker sends bare local bounds ("2026-10-16T00:00:00",
    // no offset); Npgsql rejects DateTimeKind.Unspecified against timestamptz.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}

using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Order frequency and revenue per warehouse for the dashboard pie chart
/// (Stage 24). Aggregates the <c>analytics."OrderReadModels"</c> rows in SQL;
/// cancelled orders are excluded, as in <see cref="GetSalesDynamicsQuery"/>.
/// </summary>
public sealed record GetOrdersByWarehouseQuery(DateTime? From, DateTime? To)
    : IQuery<IReadOnlyList<OrdersByWarehouseDto>>;

public sealed class GetOrdersByWarehouseQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetOrdersByWarehouseQuery, IReadOnlyList<OrdersByWarehouseDto>>
{
    public async Task<IReadOnlyList<OrdersByWarehouseDto>> Handle(
        GetOrdersByWarehouseQuery request, CancellationToken cancellationToken)
    {
        var (from, to) = AnalyticsPeriod.Resolve(request.From, request.To);

        return await db.OrderReadModels
            .AsNoTracking()
            .Where(o => o.Status != OrderStatus.Cancelled
                        && o.CreatedAt >= from
                        && o.CreatedAt <= to)
            .GroupBy(o => new { o.WarehouseId, o.WarehouseName })
            .Select(g => new OrdersByWarehouseDto
            {
                WarehouseId = g.Key.WarehouseId,
                WarehouseName = g.Key.WarehouseName,
                OrderCount = g.Count(),
                Revenue = g.Sum(o => o.TotalAmount),
            })
            .OrderByDescending(row => row.OrderCount)
            .ThenBy(row => row.WarehouseName)
            .ToListAsync(cancellationToken);
    }
}

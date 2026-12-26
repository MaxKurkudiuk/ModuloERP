using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Dashboard KPIs (Stage 22, Step 5). Counts come exclusively from the
/// <c>analytics</c> read models, so the endpoint never joins <c>core</c>,
/// <c>inventory</c> or <c>sales</c>.
/// </summary>
public sealed record GetDashboardSummaryQuery : IQuery<AnalyticsSummaryDto>;

public sealed class GetDashboardSummaryQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetDashboardSummaryQuery, AnalyticsSummaryDto>
{
    public async Task<AnalyticsSummaryDto> Handle(
        GetDashboardSummaryQuery request, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        return new AnalyticsSummaryDto
        {
            ItemsCount = await db.ItemReadModels.CountAsync(cancellationToken),
            WarehousesCount = await db.WarehouseReadModels.CountAsync(cancellationToken),
            ActiveOrdersThisMonth = await db.OrderReadModels.CountAsync(
                o => o.Status != OrderStatus.Cancelled && o.CreatedAt >= monthStart,
                cancellationToken),
        };
    }
}

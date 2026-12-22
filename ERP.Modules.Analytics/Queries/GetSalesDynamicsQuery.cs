using System.Globalization;
using ERP.Core.CQRS;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Analytics.Queries;

/// <summary>
/// Sales dynamics for the dashboard line chart (Stage 24). Buckets the
/// <c>analytics."OrderReadModels"</c> rows by UTC day or month and returns the
/// order count and summed <c>TotalAmount</c>; cancelled orders are excluded
/// because they never produced revenue, which matches the KPI summary rule.
/// </summary>
public sealed record GetSalesDynamicsQuery(DateTime? From, DateTime? To, string? GroupBy)
    : IQuery<IReadOnlyList<SalesDynamicsDto>>;

public sealed class GetSalesDynamicsQueryHandler(AnalyticsDbContext db)
    : IRequestHandler<GetSalesDynamicsQuery, IReadOnlyList<SalesDynamicsDto>>
{
    private const string DayGrouping = "day";
    private const string MonthGrouping = "month";

    public async Task<IReadOnlyList<SalesDynamicsDto>> Handle(
        GetSalesDynamicsQuery request, CancellationToken cancellationToken)
    {
        var (from, to) = AnalyticsPeriod.Resolve(request.From, request.To);
        var groupBy = NormalizeGrouping(request.GroupBy);

        var orders = db.OrderReadModels
            .AsNoTracking()
            .Where(o => o.Status != OrderStatus.Cancelled
                        && o.CreatedAt >= from
                        && o.CreatedAt <= to);

        // The aggregate runs in SQL; only the bucket label is formatted in
        // memory, because string building inside GroupBy does not translate.
        if (groupBy == DayGrouping)
        {
            var days = await orders
                .GroupBy(o => new { o.CreatedAt.Year, o.CreatedAt.Month, o.CreatedAt.Day })
                .Select(g => new
                {
                    g.Key.Year,
                    g.Key.Month,
                    g.Key.Day,
                    OrdersCount = g.Count(),
                    Revenue = g.Sum(o => o.TotalAmount),
                })
                .OrderBy(b => b.Year).ThenBy(b => b.Month).ThenBy(b => b.Day)
                .ToListAsync(cancellationToken);

            return days
                .Select(b => new SalesDynamicsDto
                {
                    Period = new DateTime(b.Year, b.Month, b.Day).ToString(
                        "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    OrdersCount = b.OrdersCount,
                    Revenue = b.Revenue,
                })
                .ToList();
        }

        var months = await orders
            .GroupBy(o => new { o.CreatedAt.Year, o.CreatedAt.Month })
            .Select(g => new
            {
                g.Key.Year,
                g.Key.Month,
                OrdersCount = g.Count(),
                Revenue = g.Sum(o => o.TotalAmount),
            })
            .OrderBy(b => b.Year).ThenBy(b => b.Month)
            .ToListAsync(cancellationToken);

        return months
            .Select(b => new SalesDynamicsDto
            {
                Period = new DateTime(b.Year, b.Month, 1).ToString(
                    "yyyy-MM", CultureInfo.InvariantCulture),
                OrdersCount = b.OrdersCount,
                Revenue = b.Revenue,
            })
            .ToList();
    }

    private static string NormalizeGrouping(string? groupBy)
    {
        if (string.IsNullOrWhiteSpace(groupBy))
        {
            return DayGrouping;
        }

        var normalized = groupBy.Trim().ToLowerInvariant();
        return normalized switch
        {
            DayGrouping => DayGrouping,
            MonthGrouping => MonthGrouping,
            _ => throw new InvalidOperationException(
                "Невідомий параметр групування. Дозволено: day, month."),
        };
    }
}

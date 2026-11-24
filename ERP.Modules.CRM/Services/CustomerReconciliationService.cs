using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Rebuilds <c>CustomerOrders</c> from <c>sales."Orders"</c> (Stage 21, Step 5).
/// Used after a missed post-commit event or a legacy import. Sales is read
/// only here; the CRM transaction is the only thing written. Loyalty rows are
/// never touched — discrepancies are reported for a manual adjustment.
/// </summary>
public class CustomerReconciliationService(
    CrmDbContext crmDb,
    SalesDbContext salesDb,
    ICustomerMetricsService metrics,
    ILogger<CustomerReconciliationService> logger) : ICustomerReconciliationService
{
    private const int BatchSize = 500;
    private const int MaxMessages = 25;

    private readonly CrmDbContext _crmDb = crmDb;
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ILogger<CustomerReconciliationService> _logger = logger;

    public async Task<ReconcileResultDto> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        var result = new ReconcileResultDto();
        var messages = new List<string>();
        var affectedCustomers = new HashSet<int>();
        var lastId = 0;

        var existingCustomerIds = await _crmDb.Customers
            .AsNoTracking()
            .Select(c => c.Id)
            .ToHashSetAsync(cancellationToken);

        while (true)
        {
            var rows = await _salesDb.Orders
                .AsNoTracking()
                .Where(o => o.CustomerId != null && o.Id > lastId)
                .OrderBy(o => o.Id)
                .Take(BatchSize)
                .Select(o => new
                {
                    o.Id,
                    o.CustomerId,
                    o.TotalAmount,
                    o.Status,
                    o.CreatedAt,
                    o.PointsRedeemed,
                })
                .ToListAsync(cancellationToken);

            if (rows.Count == 0)
            {
                break;
            }

            lastId = rows[^1].Id;
            var orderIds = rows.Select(r => r.Id).ToList();

            var redeemedByOrder = await _crmDb.LoyaltyTransactions
                .AsNoTracking()
                .Where(t => t.OrderId != null
                    && orderIds.Contains(t.OrderId.Value)
                    && t.Type == LoyaltyTransactionType.Redeem)
                .ToDictionaryAsync(t => t.OrderId!.Value, t => t.Points, cancellationToken);

            foreach (var row in rows)
            {
                result.Scanned++;

                var customerId = row.CustomerId!.Value;
                if (!existingCustomerIds.Contains(customerId))
                {
                    // Without the customer an insert would violate the FK; report
                    // rather than fail the whole run.
                    AddMessage(messages, result,
                        $"Замовлення {row.Id}: клієнта {customerId} немає в CRM.");
                    continue;
                }

                var projection = await _crmDb.CustomerOrders
                    .FirstOrDefaultAsync(o => o.OrderId == row.Id, cancellationToken);

                if (projection is null)
                {
                    projection = new CustomerOrder
                    {
                        OrderId = row.Id,
                        CustomerId = customerId,
                        TotalAmount = row.TotalAmount,
                        Status = row.Status,
                        OrderedAt = EnsureUtc(row.CreatedAt),
                        PointsRedeemed = row.PointsRedeemed,
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow,
                    };

                    ApplyDates(projection, row.Status, EnsureUtc(row.CreatedAt));
                    _crmDb.CustomerOrders.Add(projection);
                    result.Created++;
                }
                else
                {
                    var changed = false;

                    if (projection.CustomerId != customerId)
                    {
                        projection.CustomerId = customerId;
                        changed = true;
                    }

                    if (projection.TotalAmount != row.TotalAmount)
                    {
                        projection.TotalAmount = row.TotalAmount;
                        changed = true;
                    }

                    if (projection.Status != row.Status)
                    {
                        projection.Status = row.Status;
                        changed = true;
                    }

                    if (projection.OrderedAt != EnsureUtc(row.CreatedAt))
                    {
                        projection.OrderedAt = EnsureUtc(row.CreatedAt);
                        changed = true;
                    }

                    changed |= ApplyDates(projection, row.Status, EnsureUtc(row.CreatedAt));

                    if (changed)
                    {
                        projection.UpdatedAt = DateTime.UtcNow;
                        result.Updated++;
                    }
                }

                affectedCustomers.Add(customerId);

                // Ledger differences are reported, never repaired here.
                if (row.PointsRedeemed > 0)
                {
                    redeemedByOrder.TryGetValue(row.Id, out var redeemed);
                    if (redeemed != row.PointsRedeemed)
                    {
                        AddMessage(messages, result,
                            $"Замовлення {row.Id}: у замовленні списано {row.PointsRedeemed} " +
                            $"бал(ів), у ledger — {redeemed}.");
                    }
                }
            }

            await _crmDb.SaveChangesAsync(cancellationToken);
        }

        foreach (var customerId in affectedCustomers)
        {
            await _metrics.RecalculateAsync(customerId, cancellationToken);
        }

        _logger.LogInformation(
            "CRM reconcile scanned {Scanned} order(s): {Created} created, {Updated} updated, " +
            "{Discrepancies} discrepanc(ies).",
            result.Scanned, result.Created, result.Updated, result.Discrepancies);

        result.Messages = messages;
        return result;
    }

    // Stamps the revenue/cancel date the first time the projection reaches that
    // status. Returns true when it wrote something.
    private static bool ApplyDates(CustomerOrder projection, OrderStatus status, DateTime at)
    {
        if (status is OrderStatus.Paid or OrderStatus.Shipped && projection.RevenueAt is null)
        {
            projection.RevenueAt = at;
            return true;
        }

        if (status == OrderStatus.Cancelled && projection.CancelledAt is null)
        {
            projection.CancelledAt = at;
            return true;
        }

        return false;
    }

    private static void AddMessage(
        List<string> messages, ReconcileResultDto result, string message)
    {
        result.Discrepancies++;

        if (messages.Count < MaxMessages)
        {
            messages.Add(message);
        }
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}

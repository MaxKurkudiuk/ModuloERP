using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Metrics owned by CRM (Stage 21, Step 5): LTV, pipeline, order dates, RFM and
/// tier. Only Paid/Shipped orders count as revenue; Pending is pipeline;
/// Cancelled is ignored entirely (so a cancellation naturally lowers LTV and
/// can downgrade the tier).
/// <para>
/// The loyalty account carries the PostgreSQL <c>xmin</c> concurrency token, so
/// a metrics write can race a points write for the same customer. A conflict
/// clears the tracker and recomputes from scratch, up to three attempts.
/// </para>
/// </summary>
public class CustomerMetricsService(CrmDbContext crmDb, ILogger<CustomerMetricsService> logger)
    : ICustomerMetricsService
{
    private const int MaxAttempts = 3;
    private const int BatchSize = 200;

    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ILogger<CustomerMetricsService> _logger = logger;

    public async Task<bool> RecalculateAsync(
        int customerId, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var orders = await _crmDb.CustomerOrders
                .AsNoTracking()
                .Where(o => o.CustomerId == customerId)
                .Select(o => new { o.Status, o.TotalAmount, o.RevenueAt })
                .ToListAsync(cancellationToken);

            var customer = await _crmDb.Customers
                .Include(c => c.LoyaltyAccount)
                .FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken);

            if (customer is null)
            {
                return false;
            }

            var revenue = orders
                .Where(o => o.Status is OrderStatus.Paid or OrderStatus.Shipped)
                .ToList();

            var totalSpent = revenue.Sum(o => o.TotalAmount);
            var pipeline = orders
                .Where(o => o.Status == OrderStatus.Pending)
                .Sum(o => o.TotalAmount);
            var firstOrderAt = revenue.Min(o => o.RevenueAt);
            var lastOrderAt = revenue.Max(o => o.RevenueAt);

            var now = DateTime.UtcNow;
            var (score, segment) = RfmCalculator.Calculate(
                revenue.Count, totalSpent, lastOrderAt, now);
            var tier = LoyaltyTierCatalog.Resolve(totalSpent);

            customer.OrdersCount = revenue.Count;
            customer.TotalSpent = totalSpent;
            customer.PipelineAmount = pipeline;
            customer.FirstOrderAt = firstOrderAt;
            customer.LastOrderAt = lastOrderAt;
            customer.RfmScore = score;
            customer.RfmSegment = segment;
            customer.UpdatedAt = now;

            var account = customer.LoyaltyAccount;
            if (account is null)
            {
                // Broken backfill or a customer inserted outside the API; create
                // the row now so tier/points operations have something to update.
                account = new LoyaltyAccount
                {
                    CustomerId = customerId,
                    PointsBalance = 0,
                    UpdatedAt = now,
                };
                _crmDb.LoyaltyAccounts.Add(account);
            }

            account.Tier = tier;
            account.UpdatedAt = now;

            try
            {
                await _crmDb.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                _logger.LogWarning(
                    "Concurrency conflict recalculating metrics for customer {CustomerId} " +
                    "(attempt {Attempt} of {MaxAttempts}); retrying.",
                    customerId, attempt, MaxAttempts);

                _crmDb.ChangeTracker.Clear();
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                    && attempt < MaxAttempts)
            {
                // Two first-time writes created the loyalty account concurrently.
                _logger.LogWarning(
                    "Duplicate loyalty account for customer {CustomerId} " +
                    "(attempt {Attempt} of {MaxAttempts}); retrying.",
                    customerId, attempt, MaxAttempts);

                _crmDb.ChangeTracker.Clear();
            }
        }
    }

    public async Task<int> RecalculateAllAsync(CancellationToken cancellationToken = default)
    {
        var updated = 0;
        var lastId = 0;

        while (true)
        {
            var ids = await _crmDb.Customers
                .AsNoTracking()
                .Where(c => c.Id > lastId)
                .OrderBy(c => c.Id)
                .Take(BatchSize)
                .Select(c => c.Id)
                .ToListAsync(cancellationToken);

            if (ids.Count == 0)
            {
                break;
            }

            lastId = ids[^1];

            foreach (var id in ids)
            {
                if (await RecalculateAsync(id, cancellationToken))
                {
                    updated++;
                }
            }

            // RecalculateAsync tracks one customer + account at a time; drop the
            // batch before moving on so a long run does not grow the tracker.
            _crmDb.ChangeTracker.Clear();
        }

        return updated;
    }
}

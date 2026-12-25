using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Services;

/// <inheritdoc cref="IOrderEventService"/>
/// <remarks>
/// Orchestration moved verbatim from the legacy OrderCommittedEventHandler and
/// OrderStatusChangedCommittedEventHandler (Stage 30 Крок 5); the handlers now
/// delegate here and keep their swallow-and-log policy, and the integration
/// consumers call the same code.
/// </remarks>
public class OrderEventService(
    CrmDbContext crmDb,
    ICustomerOrderProjection projection,
    ILoyaltyService loyalty,
    ICustomerMetricsService metrics,
    ILogger<OrderEventService> logger) : IOrderEventService
{
    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ICustomerOrderProjection _projection = projection;
    private readonly ILoyaltyService _loyalty = loyalty;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ILogger<OrderEventService> _logger = logger;

    public async Task ApplyCommittedAsync(
        int orderId,
        int? customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime occurredAt,
        CancellationToken cancellationToken = default)
    {
        if (customerId is not int id || id <= 0)
        {
            // Legacy order created before CRM existed; nothing to project.
            return;
        }

        await using var transaction = await _crmDb.Database.BeginTransactionAsync(cancellationToken);

        var order = await _projection.EnsureAsync(
            orderId,
            id,
            totalAmount,
            pointsRedeemed,
            occurredAt,
            cancellationToken);

        // Reserve once. Clamped to the balance if the customer spent points
        // elsewhere between checkout and commit; the projection keeps the
        // amount actually reserved so a later restore returns the same value.
        // Skip entirely when a status event already cancelled the order (and
        // therefore already released any reservation).
        if (order.Status != CustomerOrderStatus.Cancelled)
        {
            var redeemed = await _loyalty.RedeemForOrderAsync(
                id, orderId, pointsRedeemed, cancellationToken);

            if (order.PointsRedeemed != redeemed)
            {
                order.PointsRedeemed = redeemed;
                order.UpdatedAt = DateTime.UtcNow;
                await _crmDb.SaveChangesAsync(cancellationToken);
            }
        }

        await _metrics.RecalculateAsync(id, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task ApplyStatusChangedAsync(
        int orderId,
        int? customerId,
        string newStatusName,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime occurredAt,
        CancellationToken cancellationToken = default)
    {
        if (customerId is not int id || id <= 0)
        {
            return;
        }

        if (!Enum.TryParse<CustomerOrderStatus>(newStatusName, ignoreCase: true, out var newStatus))
        {
            _logger.LogWarning(
                "Unknown order status '{Status}' in the CRM order status projection for order {OrderId}; ignoring.",
                newStatusName, orderId);
            return;
        }

        await using var transaction = await _crmDb.Database.BeginTransactionAsync(cancellationToken);

        var order = await _projection.EnsureAsync(
            orderId,
            id,
            totalAmount,
            pointsRedeemed,
            occurredAt,
            cancellationToken);

        var previous = order.Status;
        var changed = false;
        var now = DateTime.UtcNow;

        if (previous != newStatus)
        {
            if (newStatus == CustomerOrderStatus.Cancelled)
            {
                if (order.CancelledAt is null)
                {
                    order.CancelledAt = EnsureUtc(occurredAt);
                }

                // Restore first, then reverse, so a full undo never has to
                // clamp: the customer gets the reserved points back before
                // the awarded ones are taken away.
                await _loyalty.RestoreRedeemForOrderAsync(
                    id, orderId, cancellationToken);
                await _loyalty.ReverseEarnForOrderAsync(
                    id, orderId, cancellationToken);

                changed = true;
            }
            else if (newStatus is CustomerOrderStatus.Paid or CustomerOrderStatus.Shipped)
            {
                if (order.RevenueAt is null)
                {
                    order.RevenueAt = EnsureUtc(occurredAt);
                }

                // Earn once, on the first move out of Pending. Paid → Shipped
                // must not pay again.
                if (previous == CustomerOrderStatus.Pending)
                {
                    var earned = await _loyalty.EarnForOrderAsync(
                        id, orderId, order.TotalAmount, cancellationToken);

                    if (order.PointsEarned != earned)
                    {
                        order.PointsEarned = earned;
                    }
                }

                changed = true;
            }

            order.Status = newStatus;
        }

        // Guarantee the reservation even if the committed event was lost,
        // but never for a cancelled order: that would debit points for an
        // order whose checkout will not be delivered. Idempotent either way,
        // so a replay is still a no-op.
        if (order.Status != CustomerOrderStatus.Cancelled)
        {
            var redeemed = await _loyalty.RedeemForOrderAsync(
                id, orderId, pointsRedeemed, cancellationToken);

            if (order.PointsRedeemed != redeemed)
            {
                order.PointsRedeemed = redeemed;
                changed = true;
            }
        }

        if (changed)
        {
            order.UpdatedAt = now;
        }

        // Persist the projection (insert on first touch) and its status.
        await _crmDb.SaveChangesAsync(cancellationToken);

        await _metrics.RecalculateAsync(id, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value == default ? DateTime.UtcNow : value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value == default ? DateTime.UtcNow : value, DateTimeKind.Utc),
    };
}

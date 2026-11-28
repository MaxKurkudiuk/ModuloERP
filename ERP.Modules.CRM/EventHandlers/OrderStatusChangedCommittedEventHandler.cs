using ERP.Core.Events;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Services;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.EventHandlers;

/// <summary>
/// Applies a committed status change to the CRM projection (Stage 21, Step 5).
/// <para>
/// Transitions are applied against the projection's stored status, not the
/// event's <c>OldStatus</c>, so an out-of-order event (a status change arriving
/// before <see cref="OrderCommittedEvent"/>) still produces the right result:
/// <c>EnsureAsync</c> creates a Pending row, the handler then moves it forward.
/// </para>
/// <para>
/// Pending → Paid/Shipped earns points once and stamps <c>RevenueAt</c>;
/// Paid → Shipped only updates the status; Cancelled restores reserved points
/// and reverses awarded ones. A replayed event is a no-op because the ledger is
/// keyed by <c>(OrderId, Type)</c>. Failures are logged, never returned.
/// </para>
/// </summary>
public class OrderStatusChangedCommittedEventHandler(
    CrmDbContext crmDb,
    ICustomerOrderProjection projection,
    ILoyaltyService loyalty,
    ICustomerMetricsService metrics,
    ILogger<OrderStatusChangedCommittedEventHandler> logger)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ICustomerOrderProjection _projection = projection;
    private readonly ILoyaltyService _loyalty = loyalty;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ILogger<OrderStatusChangedCommittedEventHandler> _logger = logger;

    public async Task Handle(
        OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken)
    {
        if (notification.CustomerId is not int customerId || customerId <= 0)
        {
            return;
        }

        if (!Enum.TryParse<OrderStatus>(notification.NewStatus, ignoreCase: true, out var newStatus))
        {
            _logger.LogWarning(
                "Unknown order status '{Status}' in OrderStatusChangedCommittedEvent for order {OrderId}; ignoring.",
                notification.NewStatus, notification.OrderId);
            return;
        }

        try
        {
            await using var transaction = await _crmDb.Database.BeginTransactionAsync(cancellationToken);

            var order = await _projection.EnsureAsync(
                notification.OrderId,
                customerId,
                notification.TotalAmount,
                notification.PointsRedeemed,
                notification.ChangedAt,
                cancellationToken);

            var previous = order.Status;
            var changed = false;
            var now = DateTime.UtcNow;

            if (previous != newStatus)
            {
                if (newStatus == OrderStatus.Cancelled)
                {
                    if (order.CancelledAt is null)
                    {
                        order.CancelledAt = EnsureUtc(notification.ChangedAt);
                    }

                    // Restore first, then reverse, so a full undo never has to
                    // clamp: the customer gets the reserved points back before
                    // the awarded ones are taken away.
                    await _loyalty.RestoreRedeemForOrderAsync(
                        customerId, notification.OrderId, cancellationToken);
                    await _loyalty.ReverseEarnForOrderAsync(
                        customerId, notification.OrderId, cancellationToken);

                    changed = true;
                }
                else if (newStatus is OrderStatus.Paid or OrderStatus.Shipped)
                {
                    if (order.RevenueAt is null)
                    {
                        order.RevenueAt = EnsureUtc(notification.ChangedAt);
                    }

                    // Earn once, on the first move out of Pending. Paid → Shipped
                    // must not pay again.
                    if (previous == OrderStatus.Pending)
                    {
                        var earned = await _loyalty.EarnForOrderAsync(
                            customerId, notification.OrderId, order.TotalAmount, cancellationToken);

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
            if (order.Status != OrderStatus.Cancelled)
            {
                var redeemed = await _loyalty.RedeemForOrderAsync(
                    customerId, notification.OrderId, notification.PointsRedeemed, cancellationToken);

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

            await _metrics.RecalculateAsync(customerId, cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to apply status {NewStatus} for order {OrderId} in CRM. " +
                "Reconcile can repair the projection.",
                notification.NewStatus, notification.OrderId);
        }
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value == default ? DateTime.UtcNow : value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value == default ? DateTime.UtcNow : value, DateTimeKind.Utc),
    };
}

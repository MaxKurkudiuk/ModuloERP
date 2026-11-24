using ERP.Core.Events;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Services;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.EventHandlers;

/// <summary>
/// Projects a freshly committed sales order into CRM (Stage 21, Step 5):
/// creates the <see cref="Entities.CustomerOrder"/> row, reserves the points
/// the customer spent, and recalculates metrics (the new order shows as
/// pipeline, not revenue). Everything happens in one CRM transaction; a
/// failure is logged (the order itself is already committed) and never turns
/// into an HTTP 500 for Sales.
/// </summary>
public class OrderCommittedEventHandler(
    CrmDbContext crmDb,
    ICustomerOrderProjection projection,
    ILoyaltyService loyalty,
    ICustomerMetricsService metrics,
    ILogger<OrderCommittedEventHandler> logger)
    : INotificationHandler<OrderCommittedEvent>
{
    private readonly CrmDbContext _crmDb = crmDb;
    private readonly ICustomerOrderProjection _projection = projection;
    private readonly ILoyaltyService _loyalty = loyalty;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ILogger<OrderCommittedEventHandler> _logger = logger;

    public async Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
    {
        if (notification.CustomerId is not int customerId || customerId <= 0)
        {
            // Legacy order created before CRM existed; nothing to project.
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
                notification.CreatedAt,
                cancellationToken);

            // Reserve once. Clamped to the balance if the customer spent points
            // elsewhere between checkout and commit; the projection keeps the
            // amount actually reserved so a later restore returns the same value.
            // Skip entirely when a status event already cancelled the order (and
            // therefore already released any reservation).
            if (order.Status != OrderStatus.Cancelled)
            {
                var redeemed = await _loyalty.RedeemForOrderAsync(
                    customerId, notification.OrderId, notification.PointsRedeemed, cancellationToken);

                if (order.PointsRedeemed != redeemed)
                {
                    order.PointsRedeemed = redeemed;
                    order.UpdatedAt = DateTime.UtcNow;
                    await _crmDb.SaveChangesAsync(cancellationToken);
                }
            }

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
                "Failed to project order {OrderId} into CRM. " +
                "Status changes still update the projection; reconcile can repair a missing row.",
                notification.OrderId);
        }
    }
}

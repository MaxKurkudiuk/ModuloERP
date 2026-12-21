using ERP.Core.Events;
using ERP.Modules.CRM.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="OrderCommittedEvent"/> (Stage 21, Step 5):
/// delegates the projection to <see cref="IOrderEventService"/>, the same
/// implementation the Крок 5 integration consumer calls. A failure is logged
/// (the order itself is already committed) and never turns into an HTTP 500
/// for Sales.
/// </summary>
public class OrderCommittedEventHandler(
    IOrderEventService orderEvents,
    ILogger<OrderCommittedEventHandler> logger)
    : INotificationHandler<OrderCommittedEvent>
{
    public async Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            await orderEvents.ApplyCommittedAsync(
                notification.OrderId,
                notification.CustomerId,
                notification.TotalAmount,
                notification.PointsRedeemed,
                notification.CreatedAt,
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} into CRM. " +
                "Status changes still update the projection; reconcile can repair a missing row.",
                notification.OrderId);
        }
    }
}

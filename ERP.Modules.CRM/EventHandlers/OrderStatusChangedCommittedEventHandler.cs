using ERP.Core.Events;
using ERP.Modules.CRM.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="OrderStatusChangedCommittedEvent"/>
/// (Stage 21, Step 5): delegates the projection to <see cref="IOrderEventService"/>,
/// the same implementation the Крок 5 integration consumer calls. Transitions are
/// applied against the projection's stored status; a replayed event is a no-op
/// (the loyalty ledger is keyed by (OrderId, Type)). Failures are logged, never
/// returned.
/// </summary>
public class OrderStatusChangedCommittedEventHandler(
    IOrderEventService orderEvents,
    ILogger<OrderStatusChangedCommittedEventHandler> logger)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    public async Task Handle(
        OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            await orderEvents.ApplyStatusChangedAsync(
                notification.OrderId,
                notification.CustomerId,
                notification.NewStatus,
                notification.TotalAmount,
                notification.PointsRedeemed,
                notification.ChangedAt,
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
                "Failed to apply status {NewStatus} for order {OrderId} in CRM. " +
                "Reconcile can repair the projection.",
                notification.NewStatus, notification.OrderId);
        }
    }
}

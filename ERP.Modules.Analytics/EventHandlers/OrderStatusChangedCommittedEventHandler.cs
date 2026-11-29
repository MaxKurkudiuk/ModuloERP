using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the order read model when Sales publishes
/// <see cref="OrderStatusChangedCommittedEvent"/> (Stage 22, Step 4). A
/// transition to <c>Cancelled</c> also drains the pending stock-movement
/// journal, because the cancellation restores stock via movements. Statuses
/// travel as strings, so the comparison goes through
/// <see cref="OrderStatus"/> (the sales enum the event mirrors). The event is
/// published after the sales transaction commits; a projection failure is
/// logged and never turns the request into an HTTP 500.
/// </summary>
public class OrderStatusChangedCommittedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<OrderStatusChangedCommittedEventHandler> logger)
    : INotificationHandler<OrderStatusChangedCommittedEvent>
{
    public async Task Handle(OrderStatusChangedCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var isCancelled = string.Equals(
                notification.NewStatus,
                OrderStatus.Cancelled.ToString(),
                StringComparison.Ordinal);

            if (options.Value.IsInline)
            {
                await projector.ProjectOrderAsync(notification.OrderId);
                if (isCancelled)
                {
                    await projector.ProjectPendingMovementsAsync();
                }
            }
            else
            {
                queue.TryEnqueue(new ProjectOrderJob(notification.OrderId));
                if (isCancelled)
                {
                    queue.TryEnqueue(new ProjectMovementsJob());
                }
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model (status {NewStatus}).",
                notification.OrderId,
                notification.NewStatus);
        }
    }
}

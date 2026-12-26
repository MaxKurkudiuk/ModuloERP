using ERP.Core.Events;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Marks the order read model cancelled when Sales publishes
/// <see cref="OrderCancelledCommittedEvent"/> (Stage 22, Step 4). Since
/// Stage 31 Крок 3 this is a status-only update — the cancellation fact
/// carries no full order data, and the stock restoration is projected from
/// the Inventory fact cascade (ORD- movements + absolute levels), not from a
/// source drain here. Idempotent with
/// <see cref="OrderStatusChangedCommittedEventHandler"/>: both apply the same
/// terminal status, and the projection never creates duplicates. The event is
/// published after the sales transaction commits; a projection failure is
/// logged and never turns the request into an HTTP 500.
/// </summary>
public class OrderCancelledCommittedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<OrderCancelledCommittedEventHandler> logger)
    : INotificationHandler<OrderCancelledCommittedEvent>
{
    public async Task Handle(OrderCancelledCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var data = new OrderStatusProjectionData(notification.OrderId, OrderStatus.Cancelled);

            if (options.Value.IsInline)
            {
                await projector.ProjectOrderStatusAsync(data);
            }
            else
            {
                queue.TryEnqueue(new ProjectOrderStatusJob(data));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} cancellation.",
                notification.OrderId);
        }
    }
}

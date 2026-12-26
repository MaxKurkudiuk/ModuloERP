using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Applies an order-status transition when Sales publishes
/// <see cref="OrderStatusChangedCommittedEvent"/> (Stage 22, Step 4). Since
/// Stage 31 Крок 3 this is a status-only update — the event carries no full
/// order data, and the cancelled-order stock restoration is projected from
/// the Inventory fact cascade (ORD- movements + absolute levels), not from a
/// source drain here. Statuses travel as strings and are parsed against the
/// Analytics enum mirror; an unknown string is logged and skipped (ADR 0004
/// §4 — visible, never a silent default). The event is published after the
/// sales transaction commits; a projection failure is logged and never turns
/// the request into an HTTP 500.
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
            if (!ContractProjectionMapper.TryParseOrderStatus(notification.NewStatus, out var status))
            {
                logger.LogWarning(
                    "OrderStatusChangedCommittedEvent for order {OrderId} carries unknown status '{NewStatus}'; projection skipped.",
                    notification.OrderId, notification.NewStatus);
                return;
            }

            var data = new OrderStatusProjectionData(notification.OrderId, status);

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
                "Failed to project order {OrderId} status ({NewStatus}).",
                notification.OrderId, notification.NewStatus);
        }
    }
}

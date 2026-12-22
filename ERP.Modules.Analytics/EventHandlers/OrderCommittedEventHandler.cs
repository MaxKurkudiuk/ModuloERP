using ERP.Core.Events;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the order read model when Sales publishes
/// <see cref="OrderCommittedEvent"/> (Stage 22, Step 4). Since Stage 31 Крок 3
/// the handler maps the event payload onto a normalized projection record —
/// the projector reads no source schema, and the order's stock levels are
/// refreshed separately by the Inventory post-commit StockLevelChanged facts
/// (not by a source drain here). A committed order is always created Pending,
/// so the projection defaults the status; transitions arrive as
/// <see cref="OrderStatusChangedCommittedEvent"/> facts. The event is
/// published after the sales transaction commits; a projection failure is
/// logged and never turns the request into an HTTP 500.
/// </summary>
public class OrderCommittedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<OrderCommittedEventHandler> logger)
    : INotificationHandler<OrderCommittedEvent>
{
    public async Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var data = new OrderProjectionData(
                notification.OrderId,
                notification.UserId,
                notification.CustomerId,
                notification.CustomerName,
                notification.CustomerPhone,
                OrderStatus.Pending,
                notification.WarehouseId,
                notification.TotalAmount,
                notification.Items.Count,
                notification.CreatedAt);

            if (options.Value.IsInline)
            {
                await projector.ProjectOrderAsync(data);
            }
            else
            {
                queue.TryEnqueue(new ProjectOrderJob(data));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model.",
                notification.OrderId);
        }
    }
}

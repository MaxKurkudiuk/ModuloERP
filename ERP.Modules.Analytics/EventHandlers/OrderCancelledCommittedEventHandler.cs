using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the order read model when Sales publishes
/// <see cref="OrderCancelledCommittedEvent"/> (Stage 22, Step 4) and drains the
/// pending stock-movement journal — the cancellation restores stock via
/// movements. This handler is idempotent with the
/// <see cref="OrderStatusChangedCommittedEventHandler"/>: both project the same
/// order row, and the projector never creates duplicates. The event is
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
            if (options.Value.IsInline)
            {
                await projector.ProjectOrderAsync(notification.OrderId);
                await projector.ProjectPendingMovementsAsync();
            }
            else
            {
                queue.TryEnqueue(new ProjectOrderJob(notification.OrderId));
                queue.TryEnqueue(new ProjectMovementsJob());
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model and pending movements.",
                notification.OrderId);
        }
    }
}

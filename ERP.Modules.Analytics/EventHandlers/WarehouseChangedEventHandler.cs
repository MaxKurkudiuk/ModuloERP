using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the warehouse read model when Inventory publishes
/// <see cref="WarehouseChangedEvent"/> (Stage 22, Step 4). A deleted warehouse
/// removes the read row and its stock-level rows (movements are kept). The
/// event is published after the inventory write commits; a projection failure
/// is logged and never turns the request into an HTTP 500.
/// </summary>
public class WarehouseChangedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<WarehouseChangedEventHandler> logger)
    : INotificationHandler<WarehouseChangedEvent>
{
    public async Task Handle(WarehouseChangedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = notification.ChangeType == WarehouseChangeType.Deleted;

            if (options.Value.IsInline)
            {
                await projector.ProjectWarehouseAsync(notification.WarehouseId, deleted);
            }
            else
            {
                queue.TryEnqueue(new ProjectWarehouseJob(notification.WarehouseId, deleted));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project warehouse {WarehouseId} read model.",
                notification.WarehouseId);
        }
    }
}

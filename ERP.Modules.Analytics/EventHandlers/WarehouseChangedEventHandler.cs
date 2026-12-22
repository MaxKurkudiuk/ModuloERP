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
/// removes the read row and its stock-level rows (movements are kept). Since
/// Stage 31 Крок 3 the handler maps the event payload onto a normalized
/// projection record — the projector reads no source schema. The event is
/// published after the inventory write commits; a projection failure is logged
/// and never turns the request into an HTTP 500.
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
            var data = new WarehouseProjectionData(
                notification.WarehouseId,
                notification.Name,
                notification.Location,
                notification.ChangeType == WarehouseChangeType.Deleted);

            if (options.Value.IsInline)
            {
                await projector.ProjectWarehouseAsync(data);
            }
            else
            {
                queue.TryEnqueue(new ProjectWarehouseJob(data));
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

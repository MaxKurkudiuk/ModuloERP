using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the item read model when the catalog publishes
/// <see cref="ItemChangedEvent"/> (Stage 22, Step 4). Since Stage 31 Крок 3
/// the handler maps the event payload onto a normalized projection record —
/// the projector reads no source schema. Item deletion does not exist yet,
/// so the read row is only ever upserted. The event is published after the
/// catalog write commits; a projection failure is logged and never turns the
/// request into an HTTP 500.
/// </summary>
public class ItemChangedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<ItemChangedEventHandler> logger)
    : INotificationHandler<ItemChangedEvent>
{
    public async Task Handle(ItemChangedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            var data = new ItemProjectionData(
                notification.ItemId, notification.Code, notification.Name, notification.BasePrice);

            if (options.Value.IsInline)
            {
                await projector.ProjectItemAsync(data);
            }
            else
            {
                queue.TryEnqueue(new ProjectItemJob(data));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project item {ItemId} read model.",
                notification.ItemId);
        }
    }
}

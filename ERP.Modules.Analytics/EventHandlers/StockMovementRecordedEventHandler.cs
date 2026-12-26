using ERP.Core.Events;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Analytics.EventHandlers;

/// <summary>
/// Projects the movements read model when Inventory publishes
/// <see cref="StockMovementRecordedEvent"/> (Stage 31 Крок 3: the legacy
/// counterpart of the movements contract, born from the integration-event
/// bridge — the movements projection no longer drains the source journal).
/// The Type string is parsed against the Analytics enum mirror; an unknown
/// value is logged and skipped (ADR 0004 §4). The event is published after
/// the inventory write commits; a projection failure is logged and never
/// turns the request into an HTTP 500.
/// </summary>
public class StockMovementRecordedEventHandler(
    IReadModelProjector projector,
    IReadModelQueue queue,
    IOptions<AnalyticsOptions> options,
    ILogger<StockMovementRecordedEventHandler> logger)
    : INotificationHandler<StockMovementRecordedEvent>
{
    public async Task Handle(StockMovementRecordedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            if (!ContractProjectionMapper.TryParseMovementType(notification.Type, out var type))
            {
                logger.LogWarning(
                    "StockMovementRecordedEvent {MovementId} carries unknown type '{Type}'; projection skipped.",
                    notification.MovementId, notification.Type);
                return;
            }

            var data = new MovementProjectionData(
                notification.MovementId, type, notification.Quantity, notification.CreatedBy,
                notification.CreatedAt, notification.ItemId, notification.SourceWarehouseId,
                notification.TargetWarehouseId, notification.Reference);

            if (options.Value.IsInline)
            {
                await projector.ProjectMovementAsync(data, cancellationToken);
            }
            else
            {
                queue.TryEnqueue(new ProjectMovementJob(data));
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project movement {MovementId} read model.",
                notification.MovementId);
        }
    }
}

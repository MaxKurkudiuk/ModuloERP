using ERP.Contracts.Inventory;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="StockMovementRecordedIntegrationEvent"/>
/// (activated by Stage 31 Крок 3): upserts one movements read row from the
/// event payload via <see cref="IReadModelProjector"/>, mirroring the legacy
/// <c>StockMovementRecordedEventHandler</c>. The Type string is parsed against
/// the Analytics enum mirror; an unknown value is logged and skipped (ADR
/// 0004 §4). Idempotent by MovementId — the Dual double-delivery and any
/// redelivery re-upsert the same row. Direct projection, no in-process queue;
/// failures are logged and acked.
/// </summary>
public class AnalyticsStockMovementRecordedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsStockMovementRecordedConsumer> logger)
    : IConsumer<StockMovementRecordedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<StockMovementRecordedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            var data = ContractProjectionMapper.ToMovementData(message);
            if (data is null)
            {
                logger.LogWarning(
                    "StockMovementRecordedIntegrationEvent {MovementId} carries unknown type '{Type}'; projection skipped.",
                    message.MovementId, message.Type);
                return;
            }

            await projector.ProjectMovementAsync(data, context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project movement {MovementId} read model.",
                message.MovementId);
        }
    }
}

using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCancelledIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the order read model and drains the pending
/// stock-movement journal — the cancellation restores stock via movements —
/// mirroring the legacy MediatR handler. Idempotent with the status-changed
/// consumer: both project the same order row and the projector never creates
/// duplicates. Direct projection, no in-process queue; failures are logged
/// and acked.
/// </summary>
public class AnalyticsOrderCancelledConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsOrderCancelledConsumer> logger)
    : IConsumer<OrderCancelledIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderCancelledIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await projector.ProjectOrderAsync(message.OrderId);
            await projector.ProjectPendingMovementsAsync(context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model and pending movements.",
                message.OrderId);
        }
    }
}

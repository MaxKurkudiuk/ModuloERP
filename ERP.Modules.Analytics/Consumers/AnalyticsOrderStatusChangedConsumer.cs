using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Sales.Entities;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderStatusChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the order read model; a transition to
/// <c>Cancelled</c> also drains the pending stock-movement journal, because
/// the cancellation restores stock via movements — mirroring the legacy
/// MediatR handler. Statuses travel as strings, so the comparison goes
/// through <see cref="OrderStatus"/> (the sales enum the event mirrors).
/// Direct projection, no in-process queue; failures are logged and acked.
/// </summary>
public class AnalyticsOrderStatusChangedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsOrderStatusChangedConsumer> logger)
    : IConsumer<OrderStatusChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderStatusChangedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            var isCancelled = string.Equals(
                message.NewStatus,
                OrderStatus.Cancelled.ToString(),
                StringComparison.Ordinal);

            await projector.ProjectOrderAsync(message.OrderId);
            if (isCancelled)
            {
                await projector.ProjectPendingMovementsAsync(context.CancellationToken);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model (status {NewStatus}).",
                message.OrderId, message.NewStatus);
        }
    }
}

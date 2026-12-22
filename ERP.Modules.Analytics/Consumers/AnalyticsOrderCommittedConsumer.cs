using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the order read model and drains the pending
/// stock-movement journal — the order's stock deduction was committed
/// together with the order — mirroring the legacy MediatR handler. Direct
/// projection, no in-process queue; failures are logged and acked.
/// </summary>
public class AnalyticsOrderCommittedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsOrderCommittedConsumer> logger)
    : IConsumer<OrderCommittedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderCommittedIntegrationEvent> context)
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

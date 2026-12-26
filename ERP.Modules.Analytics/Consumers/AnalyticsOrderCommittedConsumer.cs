using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the order read model from the event payload via
/// <see cref="IReadModelProjector"/>, mirroring the legacy MediatR handler
/// (Stage 31 Крок 3: payload-driven, no source re-read; the order's stock
/// levels are refreshed separately by the Inventory post-commit
/// StockLevelChanged facts). A committed order is always created Pending, so
/// the projection defaults the status. Direct projection, no in-process
/// queue; failures are logged and acked.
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
            await projector.ProjectOrderAsync(ContractProjectionMapper.ToOrderData(message));
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} read model.",
                message.OrderId);
        }
    }
}

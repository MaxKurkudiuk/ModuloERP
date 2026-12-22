using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCancelledIntegrationEvent"/>
/// (Stage 30 Крок 5): marks the order read model cancelled (Stage 31 Крок 3:
/// status-only update — the cancellation fact carries no full order data, and
/// the stock restoration is projected from the Inventory fact cascade).
/// Idempotent with the status-changed consumer: both apply the same terminal
/// status and the projector never creates duplicates. Direct projection, no
/// in-process queue; failures are logged and acked.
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
            await projector.ProjectOrderStatusAsync(
                ContractProjectionMapper.ToOrderCancelledData(message));
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} cancellation.",
                message.OrderId);
        }
    }
}

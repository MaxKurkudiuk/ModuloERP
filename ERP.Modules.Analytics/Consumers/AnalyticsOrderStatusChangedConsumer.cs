using ERP.Contracts.Sales;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderStatusChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): applies the status transition to the order read model
/// (Stage 31 Крок 3: status-only update — the event carries no full order
/// data; the cancelled-order stock restoration is projected from the
/// Inventory fact cascade). Statuses travel as strings and are parsed against
/// the Analytics enum mirror; an unknown string is logged and skipped (ADR
/// 0004 §4). Direct projection, no in-process queue; failures are logged and
/// acked.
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
            var data = ContractProjectionMapper.ToOrderStatusData(message);
            if (data is null)
            {
                logger.LogWarning(
                    "OrderStatusChangedIntegrationEvent for order {OrderId} carries unknown status '{NewStatus}'; projection skipped.",
                    message.OrderId, message.NewStatus);
                return;
            }

            await projector.ProjectOrderStatusAsync(data);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} status ({NewStatus}).",
                message.OrderId, message.NewStatus);
        }
    }
}

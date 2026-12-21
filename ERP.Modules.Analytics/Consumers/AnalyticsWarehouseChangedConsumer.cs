using ERP.Contracts.Inventory;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="WarehouseChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts (or removes, on Deleted) the warehouse read
/// model via <see cref="IReadModelProjector"/>, mirroring the legacy MediatR
/// handler. Direct projection, no in-process queue — see the item consumer's
/// doc. Idempotent by key; failures are logged and acked.
/// </summary>
public class AnalyticsWarehouseChangedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsWarehouseChangedConsumer> logger)
    : IConsumer<WarehouseChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<WarehouseChangedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            var deleted = message.ChangeType == WarehouseChangeType.Deleted;
            await projector.ProjectWarehouseAsync(message.WarehouseId, deleted);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project warehouse {WarehouseId} read model.",
                message.WarehouseId);
        }
    }
}

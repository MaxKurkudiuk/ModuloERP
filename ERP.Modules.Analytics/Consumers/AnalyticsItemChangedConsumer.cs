using ERP.Contracts.Core;
using ERP.Modules.Analytics.Projections;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Analytics.Consumers;

/// <summary>
/// Integration consumer for <see cref="ItemChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): upserts the item read model from the event payload via
/// <see cref="IReadModelProjector"/>, mirroring the legacy MediatR handler
/// (Stage 31 Крок 3: payload-driven, no source re-read). Unlike the handler,
/// the consumer always projects directly (never through the in-process
/// queue): the broker already provides the async hop and the retry, so the
/// queue would only add a drop risk.
/// <para>
/// Idempotency: the projector upserts by key — re-projecting the same item
/// never creates duplicates. Failures are logged and acked (same policy as
/// the legacy handler; the rebuild/reconcile endpoints are the repair path).
/// </para>
/// </summary>
public class AnalyticsItemChangedConsumer(
    IReadModelProjector projector,
    ILogger<AnalyticsItemChangedConsumer> logger)
    : IConsumer<ItemChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<ItemChangedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await projector.ProjectItemAsync(ContractProjectionMapper.ToItemData(message));
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project item {ItemId} read model.",
                message.ItemId);
        }
    }
}

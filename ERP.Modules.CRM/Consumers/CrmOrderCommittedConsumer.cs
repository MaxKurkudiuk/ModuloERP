using ERP.Contracts.Sales;
using ERP.Modules.CRM.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 30 Крок 5): projects the committed order into CRM via
/// <see cref="IOrderEventService"/>, the same implementation the legacy
/// MediatR handler uses.
/// <para>
/// Idempotency: the projection row is keyed by OrderId and the loyalty
/// ledger by (OrderId, Type), so a redelivered event is a no-op. Legacy
/// orders (CustomerId null or &lt;= 0) are skipped inside the service.
/// </para>
/// <para>
/// Error policy: failures are swallowed and logged (same as the legacy
/// handler) — status changes still update the projection and reconcile can
/// repair a missing row.
/// </para>
/// </summary>
public class CrmOrderCommittedConsumer(
    IOrderEventService orderEvents,
    ILogger<CrmOrderCommittedConsumer> logger)
    : IConsumer<OrderCommittedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderCommittedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await orderEvents.ApplyCommittedAsync(
                message.OrderId,
                message.CustomerId,
                message.TotalAmount,
                message.PointsRedeemed,
                message.OccurredAt,
                context.CancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Parity with the legacy handler: cancellation must propagate —
            // swallowing it would ack the message unprocessed (the projection
            // would then wait for reconcile).
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to project order {OrderId} into CRM from the integration event. " +
                "Status changes still update the projection; reconcile can repair a missing row.",
                message.OrderId);
        }
    }
}

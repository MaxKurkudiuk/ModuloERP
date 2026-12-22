using ERP.Contracts.Sales;
using ERP.Modules.CRM.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderStatusChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): applies the committed status change to the CRM
/// projection via <see cref="IOrderEventService"/>, the same implementation
/// the legacy MediatR handler uses.
/// <para>
/// Idempotency: the loyalty ledger is keyed by (OrderId, Type) — a replayed
/// event is a no-op. Transitions are applied against the projection's stored
/// status, so an out-of-order event still produces the right result. Legacy
/// orders (CustomerId null or &lt;= 0) are skipped inside the service.
/// </para>
/// <para>
/// Error policy: failures are swallowed and logged (same as the legacy
/// handler); reconcile can repair the projection.
/// </para>
/// </summary>
public class CrmOrderStatusChangedConsumer(
    IOrderEventService orderEvents,
    ILogger<CrmOrderStatusChangedConsumer> logger)
    : IConsumer<OrderStatusChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderStatusChangedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await orderEvents.ApplyStatusChangedAsync(
                message.OrderId,
                message.CustomerId,
                message.NewStatus,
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
                "Failed to apply status {NewStatus} for order {OrderId} in CRM from the integration event. " +
                "Reconcile can repair the projection.",
                message.NewStatus, message.OrderId);
        }
    }
}

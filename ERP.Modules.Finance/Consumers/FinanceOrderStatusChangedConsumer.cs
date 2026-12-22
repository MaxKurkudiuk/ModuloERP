using ERP.Contracts.Sales;
using ERP.Modules.Finance.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderStatusChangedIntegrationEvent"/>
/// (Stage 30 Крок 5): issues the fiscal receipt when the order moves to Paid
/// through <see cref="IFiscalService"/>, mirroring the legacy MediatR handler.
/// <para>
/// Idempotency key: <see cref="IFiscalService.IssueReceiptAsync"/> is
/// idempotent per order (an existing receipt is returned as-is), so a
/// redelivered event never duplicates the document.
/// </para>
/// <para>
/// Error policy: failures propagate (same as the legacy handler, whose retries
/// ride the Stage 23 outbox) — MassTransit retries and eventually dead-letters.
/// Known provider failures never reach here as exceptions: they are stored as
/// a Failed receipt row (reissue via the API).
/// </para>
/// </summary>
public class FinanceOrderStatusChangedConsumer(
    IFiscalService fiscal,
    ILogger<FinanceOrderStatusChangedConsumer> logger)
    : IConsumer<OrderStatusChangedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderStatusChangedIntegrationEvent> context)
    {
        var message = context.Message;

        // Stage 31 Крок 2 (ADR 0003): the status is a contract-owned string —
        // no Sales enum parsing across the module boundary.
        if (!string.Equals(message.NewStatus, "Paid", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        logger.LogInformation(
            "Замовлення {OrderId} переведено у Paid; створюю фіскальний чек.", message.OrderId);

        await fiscal.IssueReceiptAsync(message.OrderId, context.CancellationToken);
    }
}

using ERP.Contracts.Finance;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Consumers;

/// <summary>
/// Integration consumer for <see cref="InvoicePaidIntegrationEvent"/>
/// (Stage 31 Крок 2, ADR 0003): applies <c>Order.PaymentStatus = Paid</c>
/// through <see cref="ISalesService.UpdateOrderPaymentStatusAsync"/> — the
/// Sales-internal method Finance used to call directly before the decoupling.
/// The method itself republishes <c>PaymentStatusChangedIntegrationEvent</c>
/// so Analytics/CRM learn about the outcome without reading the Sales schema.
/// <para>
/// Idempotency: state-based, by the order's natural key —
/// <see cref="ISalesService.UpdateOrderPaymentStatusAsync"/> is a no-op when
/// the target status already holds (the same-status early return also skips
/// the republish), and an invoice transitions Issued → Paid exactly once, so
/// a redelivered event cannot move the state backwards. This covers the
/// plan's (OrderId, InvoiceId, EventType) key for the only sequence the
/// Finance transition rules allow. Concurrent duplicate deliveries (two
/// readers seeing Unpaid at once) are the known gap: the RabbitMQ prefetch
/// serialises per-channel delivery, and MessageId-level inbox dedup is
/// deferred to Stage 33+ (MessagingExtension policy).
/// </para>
/// <para>
/// Error policy: a missing order is data (log + ack — a retry cannot recreate
/// it); anything else propagates so MassTransit retries and eventually
/// dead-letters. That includes a transition-rule rejection — e.g. the
/// terminal Cancelled state (unreachable through the application flow:
/// cancelling an order resets PaymentStatus to Unpaid; only a data
/// correction or a future cancellation saga can set it). The anomaly is
/// deliberately left visible in the DLQ for ops instead of being silently
/// acked.
/// </para>
/// </summary>
public class SalesInvoicePaidConsumer(
    ISalesService sales,
    ILogger<SalesInvoicePaidConsumer> logger)
    : IConsumer<InvoicePaidIntegrationEvent>
{
    public async Task Consume(ConsumeContext<InvoicePaidIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await sales.UpdateOrderPaymentStatusAsync(message.OrderId, PaymentStatus.Paid);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск події оплати інвойсу {InvoiceId}.",
                message.OrderId, message.InvoiceId);
        }
    }
}

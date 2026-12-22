using ERP.Contracts.Finance;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Consumers;

/// <summary>
/// Integration consumer for <see cref="InvoiceVoidedIntegrationEvent"/>
/// (Stage 31 Крок 2, ADR 0003): applies <c>Order.PaymentStatus = Unpaid</c>
/// through <see cref="ISalesService.UpdateOrderPaymentStatusAsync"/>. In the
/// normal flow the invoice is voided from Issued, so the order is already
/// Unpaid and the update is a no-op; the consumer pins the mapping (Voided →
/// Unpaid, never Cancelled) and stays correct if a void ever reaches a
/// differently-stated order (the transition rules then decide).
/// <para>
/// Idempotency and error policy: identical to
/// <see cref="SalesInvoicePaidConsumer"/> (state-based no-op; missing order
/// is log + ack, anything else retries to the DLQ).
/// </para>
/// </summary>
public class SalesInvoiceVoidedConsumer(
    ISalesService sales,
    ILogger<SalesInvoiceVoidedConsumer> logger)
    : IConsumer<InvoiceVoidedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<InvoiceVoidedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await sales.UpdateOrderPaymentStatusAsync(message.OrderId, PaymentStatus.Unpaid);
        }
        catch (KeyNotFoundException ex)
        {
            logger.LogWarning(
                ex,
                "Замовлення {OrderId} не знайдено; пропуск події сторнування інвойсу {InvoiceId}.",
                message.OrderId, message.InvoiceId);
        }
    }
}

using ERP.Contracts.Sales;
using ERP.Modules.Finance.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 30 Крок 5): creates the order's invoice via
/// <see cref="IInvoiceCreationService"/>, the same implementation the legacy
/// MediatR handler uses.
/// <para>
/// Idempotency key: <c>Invoices.OrderId</c> — an existing invoice makes the
/// call a logged no-op, so a redelivered event never duplicates the document.
/// </para>
/// <para>
/// Error policy: failures are swallowed and logged (same as the legacy
/// handler) — the order is already committed and the invoice can be generated
/// via POST /api/finance/invoices/sync; MassTransit redelivery would not
/// help a persistently failing create, so the message is acked.
/// </para>
/// </summary>
public class FinanceOrderCommittedConsumer(
    IInvoiceCreationService invoiceCreation,
    ILogger<FinanceOrderCommittedConsumer> logger)
    : IConsumer<OrderCommittedIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderCommittedIntegrationEvent> context)
    {
        var message = context.Message;

        try
        {
            await invoiceCreation.CreateForOrderAsync(new InvoiceCreationData
            {
                OrderId = message.OrderId,
                CustomerName = message.CustomerName,
                CustomerInfo = message.CustomerInfo,
                Subtotal = message.Subtotal,
                TotalAmount = message.TotalAmount,
                // The contract carries the commit moment as OccurredAt; the
                // legacy handler used the order CreatedAt (same operation).
                IssuedAt = message.OccurredAt,
                Items = message.Items
                    .Select(i => new InvoiceCreationLine(i.ItemId, i.Code, i.Name, i.Quantity, i.UnitPrice))
                    .ToList(),
            }, context.CancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create invoice for order {OrderId} from the integration event. " +
                "Invoice can be generated via POST /api/finance/invoices/sync.",
                message.OrderId);
        }
    }
}

using ERP.Contracts.Sales;
using ERP.Modules.Finance.Services;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 30 Крок 5): creates the order's invoice via
/// <see cref="IInvoiceCreationService"/>, the same implementation the legacy
/// MediatR handler uses. Stage 31 Крок 2 (ADR 0003): also records Finance's
/// local projection of the committed order — invoice failures stay swallowed
/// (the /sync repair path), projection failures propagate (MassTransit
/// retry/DLQ) because the projection is the /sync and fiscal data source.
/// <para>
/// Idempotency key: <c>Invoices.OrderId</c> / <c>CommittedOrders.OrderId</c> —
/// an existing row makes each call a logged no-op, so a redelivered event
/// never duplicates the documents.
/// </para>
/// </summary>
public class FinanceOrderCommittedConsumer(
    IInvoiceCreationService invoiceCreation,
    ICommittedOrderProjectionService projection,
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

        // Stage 31 Крок 2 (ADR 0003): the projection is the /sync repair and
        // fiscal data source — a failure here must NOT be swallowed, so it
        // propagates and MassTransit retries (eventually dead-letters).
        await projection.RecordAsync(new CommittedOrderProjectionData
        {
            OrderId = message.OrderId,
            CustomerName = message.CustomerName,
            CustomerInfo = message.CustomerInfo,
            Subtotal = message.Subtotal,
            TotalAmount = message.TotalAmount,
            CommittedAt = message.OccurredAt,
            Lines = message.Items
                .Select(i => new CommittedOrderProjectionLine(
                    i.ItemId, i.Code, i.Name, i.Quantity, i.UnitPrice))
                .ToList(),
        }, context.CancellationToken);
    }
}

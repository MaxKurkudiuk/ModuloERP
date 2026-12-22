using ERP.Core.Events;
using ERP.Modules.Finance.Services;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.EventHandlers;

/// <summary>
/// Legacy MediatR path for <see cref="OrderCommittedEvent"/>: delegates invoice
/// creation to <see cref="IInvoiceCreationService"/>, the same implementation the
/// Крок 5 integration consumer calls. Failures stay swallowed here (the order is
/// already committed; the invoice can be generated via POST /api/finance/invoices/sync).
/// Stage 31 Крок 2 (ADR 0003): also records Finance's local projection of the
/// committed order — unlike invoice creation, a projection failure propagates
/// (the Stage 23 outbox retry re-delivers the event; invoice creation is
/// idempotent, so the retry is safe).
/// </summary>
public class OrderCommittedEventHandler(
    IInvoiceCreationService invoiceCreation,
    ICommittedOrderProjectionService projection,
    ILogger<OrderCommittedEventHandler> logger)
    : INotificationHandler<OrderCommittedEvent>
{
    public async Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            await invoiceCreation.CreateForOrderAsync(new InvoiceCreationData
            {
                OrderId = notification.OrderId,
                CustomerName = notification.CustomerName,
                CustomerInfo = notification.CustomerInfo,
                Subtotal = notification.Subtotal,
                TotalAmount = notification.TotalAmount,
                IssuedAt = notification.CreatedAt,
                Items = notification.Items
                    .Select(i => new InvoiceCreationLine(i.ItemId, i.Code, i.Name, i.Quantity, i.UnitPrice))
                    .ToList(),
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to create invoice for order {OrderId}. " +
                "Invoice can be generated via POST /api/finance/invoices/sync.",
                notification.OrderId);
        }

        await projection.RecordAsync(new CommittedOrderProjectionData
        {
            OrderId = notification.OrderId,
            CustomerName = notification.CustomerName,
            CustomerInfo = notification.CustomerInfo,
            Subtotal = notification.Subtotal,
            TotalAmount = notification.TotalAmount,
            CommittedAt = notification.CreatedAt,
            Lines = notification.Items
                .Select(i => new CommittedOrderProjectionLine(
                    i.ItemId, i.Code, i.Name, i.Quantity, i.UnitPrice))
                .ToList(),
        }, cancellationToken);
    }
}

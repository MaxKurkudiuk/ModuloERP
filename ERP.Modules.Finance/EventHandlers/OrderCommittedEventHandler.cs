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
/// </summary>
public class OrderCommittedEventHandler(
    IInvoiceCreationService invoiceCreation,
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
    }
}

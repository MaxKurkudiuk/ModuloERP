using ERP.Core.Events;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.EventHandlers;

/// <summary>
/// Observes order cancellations committed by Sales.
/// Does <b>not</b> automatically void or refund the related invoice —
/// invoice cancellation is an explicit user action in the Finance UI.
/// The Sales module already resets the order's payment status to Unpaid
/// in its cancellation branch (SalesService.UpdateOrderStatusAsync); the
/// type is no longer referenced here — Stage 31 Крок 2 removed the
/// Finance → Sales project reference.
/// </summary>
public class OrderCancelledCommittedEventHandler(
    FinanceDbContext financeDb,
    ILogger<OrderCancelledCommittedEventHandler> logger)
    : INotificationHandler<OrderCancelledCommittedEvent>
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly ILogger<OrderCancelledCommittedEventHandler> _logger = logger;

    public async Task Handle(OrderCancelledCommittedEvent notification, CancellationToken cancellationToken)
    {
        var invoice = await _financeDb.Invoices
            .FirstOrDefaultAsync(i => i.OrderId == notification.OrderId, cancellationToken);

        if (invoice is null)
        {
            _logger.LogInformation(
                "No invoice for order {OrderId}; nothing to do.", notification.OrderId);
            return;
        }

        _logger.LogInformation(
            "Order {OrderId} cancelled; invoice {InvoiceNumber} remains in {Status} status. " +
            "Cancel the invoice explicitly from the Finance UI if needed.",
            notification.OrderId, invoice.Number, invoice.Status);
    }
}

using ERP.Core.Events;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.EventHandlers;

/// <summary>
/// Voids or refunds an invoice when Sales cancels an order and the transaction commits.
/// Consumes only <see cref="OrderCancelledCommittedEvent"/> (post-commit), not
/// <see cref="ERP.Core.Events.OrderCancelledEvent"/> (pre-commit), to avoid closing
/// an invoice before the cancellation is confirmed.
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
        try
        {
            var invoice = await _financeDb.Invoices
                .FirstOrDefaultAsync(i => i.OrderId == notification.OrderId, cancellationToken);
            if (invoice is null)
            {
                _logger.LogInformation(
                    "No invoice for order {OrderId}; nothing to void/refund.", notification.OrderId);
                return;
            }

            // Already terminal — no-op.
            if (invoice.Status == InvoiceStatus.Void
                || invoice.Status == InvoiceStatus.Refunded)
            {
                _logger.LogInformation(
                    "Invoice {InvoiceNumber} already {Status}; no-op.", invoice.Number, invoice.Status);
                return;
            }

            // Not paid -> simply void.
            if (!notification.WasPaid)
            {
                invoice.Status = InvoiceStatus.Void;
                await _financeDb.SaveChangesAsync(cancellationToken);
                _logger.LogInformation(
                    "Invoice {InvoiceNumber} voided (order {OrderId} was not paid).",
                    invoice.Number, notification.OrderId);
                return;
            }

            // Paid -> record income (if not already), then refund + expense.
            await RecordIncomeIfMissingAsync(invoice, cancellationToken);

            invoice.Status = InvoiceStatus.Refunded;
            _financeDb.FinancialTransactions.Add(new FinancialTransaction
            {
                Type = TransactionType.Expense,
                Category = TransactionCategory.Refund,
                Amount = invoice.TotalAmount,
                Currency = invoice.Currency,
                ExchangeRate = invoice.ExchangeRate,
                AmountBase = invoice.TotalAmount * invoice.ExchangeRate,
                OccurredAt = notification.CancelledAt,
                Description = $"Повернення за інвойсом {invoice.Number} (замовлення #{invoice.OrderId})",
                InvoiceId = invoice.Id,
                SourceKey = $"invoice:{invoice.Id}:refund",
                CreatedBy = "system",
                CreatedAt = DateTime.UtcNow,
            });
            await _financeDb.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Invoice {InvoiceNumber} refunded (order {OrderId} was paid and cancelled).",
                invoice.Number, notification.OrderId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to process cancellation for order {OrderId}.",
                notification.OrderId);
        }
    }

    private async Task RecordIncomeIfMissingAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        var alreadyIncome = await _financeDb.FinancialTransactions
            .AnyAsync(ft => ft.SourceKey == $"invoice:{invoice.Id}:income", cancellationToken);
        if (alreadyIncome)
            return;

        _financeDb.FinancialTransactions.Add(new FinancialTransaction
        {
            Type = TransactionType.Income,
            Category = TransactionCategory.Sales,
            Amount = invoice.TotalAmount,
            Currency = invoice.Currency,
            ExchangeRate = invoice.ExchangeRate,
            AmountBase = invoice.TotalAmount * invoice.ExchangeRate,
            OccurredAt = invoice.PaidAt ?? DateTime.UtcNow,
            Description = $"Оплата інвойсу {invoice.Number} (замовлення #{invoice.OrderId})",
            InvoiceId = invoice.Id,
            SourceKey = $"invoice:{invoice.Id}:income",
            CreatedBy = "system",
            CreatedAt = DateTime.UtcNow,
        });
    }
}

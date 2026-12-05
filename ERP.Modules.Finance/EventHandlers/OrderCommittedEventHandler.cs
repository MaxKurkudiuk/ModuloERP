using ERP.Core.Events;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.EventHandlers;

/// <summary>
/// Creates an <see cref="Invoice"/> when Sales commits an order.
/// Skips if an invoice for the same order already exists (idempotency).
/// Publishes after commit, so a rolled-back order never produces an orphan invoice.
/// </summary>
public class OrderCommittedEventHandler(FinanceDbContext financeDb, ILogger<OrderCommittedEventHandler> logger)
    : INotificationHandler<OrderCommittedEvent>
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly ILogger<OrderCommittedEventHandler> _logger = logger;

    public async Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
    {
        try
        {
            // Idempotency: one invoice per order.
            var exists = await _financeDb.Invoices
                .AnyAsync(i => i.OrderId == notification.OrderId, cancellationToken);
            if (exists)
            {
                _logger.LogInformation("Invoice for order {OrderId} already exists; skipping.", notification.OrderId);
                return;
            }

            // The header and its lines must land together. Without a
            // transaction a crash between the two SaveChanges leaves an
            // invoice without items, and the replay above would skip it.
            var transaction = _financeDb.Database.CurrentTransaction is null
                ? await _financeDb.Database.BeginTransactionAsync(cancellationToken)
                : null;
            try
            {
                var issuedAt = notification.CreatedAt;
                var dueAt = issuedAt.AddDays(14);

                var invoice = new Invoice
                {
                    Number = $"INV-{issuedAt:yyyy}-{notification.OrderId:D6}",
                    OrderId = notification.OrderId,
                    CustomerName = string.IsNullOrWhiteSpace(notification.CustomerName)
                        ? ExtractCustomerName(notification.CustomerInfo)
                        : notification.CustomerName,
                    CustomerInfo = notification.CustomerInfo,
                    Currency = "UAH",
                    ExchangeRate = 1m,
                    Subtotal = notification.Subtotal,
                    TotalAmount = notification.TotalAmount,
                    Status = InvoiceStatus.Issued,
                    IssuedAt = issuedAt,
                    DueAt = dueAt,
                    CreatedAt = DateTime.UtcNow,
                };
                _financeDb.Invoices.Add(invoice);
                await _financeDb.SaveChangesAsync(cancellationToken);

                foreach (var item in notification.Items)
                {
                    _financeDb.InvoiceItems.Add(new InvoiceItem
                    {
                        InvoiceId = invoice.Id,
                        ItemId = item.ItemId,
                        ItemCode = item.Code,
                        ItemName = item.Name,
                        Quantity = item.Quantity,
                        UnitPrice = item.UnitPrice,
                        LineTotal = item.Quantity * item.UnitPrice,
                    });
                }
                await _financeDb.SaveChangesAsync(cancellationToken);

                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                _logger.LogInformation(
                    "Invoice {InvoiceNumber} created for order {OrderId}.",
                    invoice.Number, notification.OrderId);
            }
            finally
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to create invoice for order {OrderId}. " +
                "Invoice can be generated via POST /api/finance/invoices/sync.",
                notification.OrderId);
        }
    }

    private static string ExtractCustomerName(string customerInfo)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(customerInfo);
            if (doc.RootElement.TryGetProperty("name", out var name))
                return name.GetString() ?? string.Empty;
        }
        catch
        {
            // Ignore parse errors; fallback to empty.
        }
        return string.Empty;
    }
}

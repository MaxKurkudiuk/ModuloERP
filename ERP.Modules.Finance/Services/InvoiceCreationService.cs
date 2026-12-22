using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Services;

/// <inheritdoc cref="IInvoiceCreationService"/>
/// <remarks>
/// Moved verbatim from the legacy OrderCommittedEventHandler (Stage 30 Крок 5),
/// minus the try/catch: the service reports failures, the callers decide the
/// policy (both log a warning and point at the /sync repair path).
/// </remarks>
public class InvoiceCreationService(
    FinanceDbContext financeDb,
    ILogger<InvoiceCreationService> logger) : IInvoiceCreationService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly ILogger<InvoiceCreationService> _logger = logger;

    public async Task CreateForOrderAsync(InvoiceCreationData data, CancellationToken cancellationToken = default)
    {
        // Idempotency: one invoice per order.
        var exists = await _financeDb.Invoices
            .AnyAsync(i => i.OrderId == data.OrderId, cancellationToken);
        if (exists)
        {
            _logger.LogInformation("Invoice for order {OrderId} already exists; skipping.", data.OrderId);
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
            var issuedAt = data.IssuedAt;
            var dueAt = issuedAt.AddDays(14);

            var invoice = new Invoice
            {
                Number = $"INV-{issuedAt:yyyy}-{data.OrderId:D6}",
                OrderId = data.OrderId,
                CustomerName = string.IsNullOrWhiteSpace(data.CustomerName)
                    ? ExtractCustomerName(data.CustomerInfo)
                    : data.CustomerName,
                CustomerInfo = data.CustomerInfo,
                Currency = "UAH",
                ExchangeRate = 1m,
                Subtotal = data.Subtotal,
                TotalAmount = data.TotalAmount,
                Status = InvoiceStatus.Issued,
                IssuedAt = issuedAt,
                DueAt = dueAt,
                CreatedAt = DateTime.UtcNow,
            };
            _financeDb.Invoices.Add(invoice);
            await _financeDb.SaveChangesAsync(cancellationToken);

            foreach (var item in data.Items)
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
                invoice.Number, data.OrderId);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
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

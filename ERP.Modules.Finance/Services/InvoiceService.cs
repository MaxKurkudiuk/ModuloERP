using ERP.Core.Data;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Invoice management: listing, details, status transitions and sync with Sales.
/// Read-only access to <see cref="SalesDbContext"/> — no writes to the sales schema.
/// </summary>
public class InvoiceService(
    FinanceDbContext financeDb,
    SalesDbContext salesDb) : IInvoiceService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly SalesDbContext _salesDb = salesDb;

    public async Task<PagedResult<InvoiceDto>> GetInvoicesAsync(InvoiceQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _financeDb.Invoices.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Status))
            filtered = filtered.Where(i => i.Status.ToString() == query.Status);
        if (query.FromDate.HasValue)
            filtered = filtered.Where(i => i.IssuedAt >= query.FromDate.Value);
        if (query.ToDate.HasValue)
            filtered = filtered.Where(i => i.IssuedAt <= query.ToDate.Value);

        var total = await filtered.CountAsync();

        var items = await filtered
            .OrderByDescending(i => i.IssuedAt)
            .ThenByDescending(i => i.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(i => new InvoiceDto
            {
                Id = i.Id,
                Number = i.Number,
                OrderId = i.OrderId,
                CustomerName = i.CustomerName,
                CustomerInfo = i.CustomerInfo,
                Currency = i.Currency,
                ExchangeRate = i.ExchangeRate,
                Subtotal = i.Subtotal,
                TotalAmount = i.TotalAmount,
                Status = i.Status.ToString(),
                IssuedAt = i.IssuedAt,
                DueAt = i.DueAt,
                PaidAt = i.PaidAt,
                CreatedAt = i.CreatedAt,
            })
            .ToListAsync();

        return new PagedResult<InvoiceDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<InvoiceDto?> GetInvoiceAsync(int id)
    {
        return await _financeDb.Invoices
            .AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new InvoiceDto
            {
                Id = i.Id,
                Number = i.Number,
                OrderId = i.OrderId,
                CustomerName = i.CustomerName,
                CustomerInfo = i.CustomerInfo,
                Currency = i.Currency,
                ExchangeRate = i.ExchangeRate,
                Subtotal = i.Subtotal,
                TotalAmount = i.TotalAmount,
                Status = i.Status.ToString(),
                IssuedAt = i.IssuedAt,
                DueAt = i.DueAt,
                PaidAt = i.PaidAt,
                CreatedAt = i.CreatedAt,
            })
            .FirstOrDefaultAsync();
    }

    public async Task<IReadOnlyList<InvoiceItemDto>> GetInvoiceItemsAsync(int invoiceId)
    {
        return await _financeDb.InvoiceItems
            .AsNoTracking()
            .Where(ii => ii.InvoiceId == invoiceId)
            .OrderBy(ii => ii.Id)
            .Select(ii => new InvoiceItemDto
            {
                Id = ii.Id,
                InvoiceId = ii.InvoiceId,
                ItemId = ii.ItemId,
                ItemCode = ii.ItemCode,
                ItemName = ii.ItemName,
                Quantity = ii.Quantity,
                UnitPrice = ii.UnitPrice,
                LineTotal = ii.LineTotal,
            })
            .ToListAsync();
    }

    public async Task<InvoiceDto> UpdateInvoiceStatusAsync(int id, string status)
    {
        var invoice = await _financeDb.Invoices
            .FirstOrDefaultAsync(i => i.Id == id)
            ?? throw new KeyNotFoundException($"Інвойс з Id={id} не знайдено.");

        var newStatus = status switch
        {
            "Paid" => InvoiceStatus.Paid,
            "Void" => InvoiceStatus.Void,
            _ => throw new InvalidOperationException(
                $"Недійсний статус інвойсу '{status}'. Дозволені: Paid, Void."),
        };

        // Same status is a no-op.
        if (invoice.Status == newStatus)
        {
            return await GetInvoiceAsync(id) ?? throw new InvalidOperationException("Інвойс не знайдено після оновлення.");
        }

        // Allowed transitions: Issued → Paid | Void.
        if (invoice.Status == InvoiceStatus.Issued)
        {
            if (newStatus != InvoiceStatus.Paid && newStatus != InvoiceStatus.Void)
                throw new InvalidOperationException(
                    $"Неможливо перевести інвойс із статусу Issued у {newStatus}.");
        }
        else
        {
            throw new InvalidOperationException(
                $"Інвойс у статусі {invoice.Status} не може бути переведений у {newStatus}.");
        }

        invoice.Status = newStatus;
        if (newStatus == InvoiceStatus.Paid)
            invoice.PaidAt = DateTime.UtcNow;

        await _financeDb.SaveChangesAsync();

        // Stage 19.3: create income transaction when invoice is paid.
        if (newStatus == InvoiceStatus.Paid)
        {
            _financeDb.FinancialTransactions.Add(new FinancialTransaction
            {
                Type = TransactionType.Income,
                Category = TransactionCategory.Sales,
                Amount = invoice.TotalAmount,
                Currency = invoice.Currency,
                ExchangeRate = invoice.ExchangeRate,
                AmountBase = invoice.TotalAmount * invoice.ExchangeRate,
                OccurredAt = DateTime.UtcNow,
                Description = $"Оплата інвойсу {invoice.Number} (замовлення #{invoice.OrderId})",
                InvoiceId = invoice.Id,
                SourceKey = $"invoice:{invoice.Id}:income",
                CreatedBy = "system",
                CreatedAt = DateTime.UtcNow,
            });
            await _financeDb.SaveChangesAsync();
        }

        return await GetInvoiceAsync(id) ?? throw new InvalidOperationException("Інвойс не знайдено після оновлення.");
    }

    public async Task<int> SyncInvoicesAsync()
    {
        // Read-only scan of sales.Orders for orders without an invoice.
        var ordersWithoutInvoice = await _salesDb.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .Where(o => !_financeDb.Invoices.Any(iv => iv.OrderId == o.Id))
            .OrderBy(o => o.Id)
            .ToListAsync();

        var created = 0;
        foreach (var order in ordersWithoutInvoice)
        {
            var number = $"INV-{order.CreatedAt:yyyy}-{order.Id:D6}";
            var invoice = new Invoice
            {
                Number = number,
                OrderId = order.Id,
                CustomerName = ExtractCustomerName(order.CustomerInfo),
                CustomerInfo = order.CustomerInfo,
                Currency = "UAH",
                ExchangeRate = 1m,
                Subtotal = order.TotalAmount,
                TotalAmount = order.TotalAmount,
                Status = InvoiceStatus.Issued,
                IssuedAt = order.CreatedAt,
                DueAt = order.CreatedAt.AddDays(14),
                CreatedAt = DateTime.UtcNow,
            };
            _financeDb.Invoices.Add(invoice);
            await _financeDb.SaveChangesAsync();

            foreach (var item in order.Items)
            {
                _financeDb.InvoiceItems.Add(new InvoiceItem
                {
                    InvoiceId = invoice.Id,
                    ItemId = item.ItemId,
                    ItemCode = "—", // Sales order items don't carry code/name; best-effort
                    ItemName = "—",
                    Quantity = item.Quantity,
                    UnitPrice = item.PriceAtSale,
                    LineTotal = item.Quantity * item.PriceAtSale,
                });
            }
            await _financeDb.SaveChangesAsync();
            created++;
        }

        return created;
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

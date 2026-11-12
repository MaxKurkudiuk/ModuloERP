using ERP.Core.Data;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Invoice management: listing, details, status transitions and sync with Sales.
/// Writes payment status to <see cref="SalesDbContext"/> when an invoice is
/// marked paid or voided.
/// </summary>
public class InvoiceService(
    FinanceDbContext financeDb,
    SalesDbContext salesDb,
    ISalesService salesService,
    ICurrencyRateService currencyRateService) : IInvoiceService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly ISalesService _salesService = salesService;
    private readonly ICurrencyRateService _currencyRateService = currencyRateService;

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
                Status = i.Status,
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
                Status = i.Status,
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

        // Sync order payment status in Sales module.
        if (newStatus == InvoiceStatus.Paid)
        {
            await _salesService.UpdateOrderPaymentStatusAsync(invoice.OrderId, PaymentStatus.Paid);
        }
        else if (newStatus == InvoiceStatus.Void)
        {
            await _salesService.UpdateOrderPaymentStatusAsync(invoice.OrderId, PaymentStatus.Unpaid);
        }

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
        // Load orders from Sales context first, then filter out those
        // that already have an invoice in Finance context. Cross-context
        // LINQ queries are not supported by EF Core, so we load both sets
        // into memory and filter.
        var orders = await _salesDb.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .OrderBy(o => o.Id)
            .ToListAsync();

        var invoiceOrderIds = await _financeDb.Invoices
            .AsNoTracking()
            .Select(i => i.OrderId)
            .ToHashSetAsync();

        var ordersWithoutInvoice = orders.Where(o => !invoiceOrderIds.Contains(o.Id)).ToList();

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

    public async Task<PagedResult<FinancialTransactionDto>> GetFinancialTransactionsAsync(TransactionQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        // Load all data into memory first: enum-to-string columns don't translate
        // to SQL reliably, so we apply all filters in memory.
        var all = await _financeDb.FinancialTransactions.AsNoTracking().ToListAsync();

        if (!string.IsNullOrWhiteSpace(query.Type))
        {
            var typeStr = query.Type.Trim().ToUpperInvariant();
            all = all.Where(f => typeStr == "INCOME" ? f.Type == TransactionType.Income : f.Type == TransactionType.Expense).ToList();
        }
        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            var catStr = query.Category.Trim().ToUpperInvariant();
            all = all.Where(f =>
                (catStr == "SALES" && f.Category == TransactionCategory.Sales) ||
                (catStr == "RENT" && f.Category == TransactionCategory.Rent) ||
                (catStr == "SALARY" && f.Category == TransactionCategory.Salary) ||
                (catStr == "PURCHASE" && f.Category == TransactionCategory.Purchase) ||
                (catStr == "REFUND" && f.Category == TransactionCategory.Refund) ||
                (catStr == "OTHER" && f.Category == TransactionCategory.Other)).ToList();
        }
        if (query.FromDate.HasValue)
            all = all.Where(f => f.OccurredAt >= query.FromDate.Value).ToList();
        if (query.ToDate.HasValue)
            all = all.Where(f => f.OccurredAt <= query.ToDate.Value).ToList();

        var total = all.Count();
        var items = all
            .OrderByDescending(f => f.OccurredAt)
            .ThenByDescending(f => f.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => FinancialTransactionDto.FromEntity(e))
            .ToList();

        return new PagedResult<FinancialTransactionDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<FinancialTransactionDto> CreateFinancialTransactionAsync(
        CreateFinancialTransactionDto dto, string createdBy)
    {
        var type = dto.Type switch
        {
            "Income" => TransactionType.Income,
            "Expense" => TransactionType.Expense,
            _ => throw new InvalidOperationException(
                $"Недійсний тип '{dto.Type}'. Дозволені: Income, Expense."),
        };

        var category = dto.Category switch
        {
            "Sales" => TransactionCategory.Sales,
            "Rent" => TransactionCategory.Rent,
            "Salary" => TransactionCategory.Salary,
            "Purchase" => TransactionCategory.Purchase,
            "Refund" => TransactionCategory.Refund,
            "Other" => TransactionCategory.Other,
            _ => throw new InvalidOperationException($"Недійсна категорія '{dto.Category}'."),
        };

        // Validate category matches type.
        var incomeCategories = new[] { TransactionCategory.Sales, TransactionCategory.Other };
        var expenseCategories = new[] { TransactionCategory.Rent, TransactionCategory.Salary, TransactionCategory.Purchase, TransactionCategory.Refund, TransactionCategory.Other };
        var validCategories = type == TransactionType.Income ? incomeCategories : expenseCategories;
        if (!validCategories.Contains(category))
        {
            throw new InvalidOperationException(
                $"Категорія '{dto.Category}' не відповідає типу '{dto.Type}'.");
        }

        var currency = string.IsNullOrWhiteSpace(dto.Currency) ? "UAH" : dto.Currency.Trim().ToUpperInvariant();
        var occurredAt = EnsureUtc(dto.OccurredAt ?? DateTime.UtcNow);
        if (occurredAt > DateTime.UtcNow.AddDays(1))
        {
            throw new InvalidOperationException("Дата не може бути з майбутнього.");
        }

        // Auto-fetch NBU rate for non-UAH currencies when not explicitly provided.
        decimal exchangeRate;
        if (currency == "UAH")
        {
            exchangeRate = 1m;
        }
        else if (dto.ExchangeRate > 0)
        {
            exchangeRate = dto.ExchangeRate;
        }
        else
        {
            exchangeRate = await _currencyRateService.GetRateAsync(currency, occurredAt);
        }

        var amountBase = dto.Amount * exchangeRate;

        var transaction = new FinancialTransaction
        {
            Type = type,
            Category = category,
            Amount = dto.Amount,
            Currency = currency,
            ExchangeRate = exchangeRate,
            AmountBase = amountBase,
            OccurredAt = occurredAt,
            Description = dto.Description.Trim(),
            InvoiceId = dto.InvoiceId,
            SourceKey = string.IsNullOrWhiteSpace(dto.SourceKey) ? null : dto.SourceKey.Trim(),
            CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim(),
            CreatedAt = DateTime.UtcNow,
        };

        _financeDb.FinancialTransactions.Add(transaction);
        await _financeDb.SaveChangesAsync();

        return FinancialTransactionDto.FromEntity(transaction);
    }

    public async Task<FinancialTransactionDto?> GetFinancialTransactionAsync(int id)
    {
        return await _financeDb.FinancialTransactions
            .AsNoTracking()
            .Where(f => f.Id == id)
            .Select(e => FinancialTransactionDto.FromEntity(e))
            .FirstOrDefaultAsync();
    }

    public async Task<FinanceSummaryDto> GetFinanceSummaryAsync(DateTime? from, DateTime? to)
    {
        var periodFrom = EnsureUtc(from ?? new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1));
        var periodTo = EnsureUtc(to ?? DateTime.UtcNow);

        var transactions = _financeDb.FinancialTransactions.AsNoTracking()
            .Where(f => f.OccurredAt >= periodFrom && f.OccurredAt <= periodTo);

        var income = await transactions
            .Where(f => f.Type == TransactionType.Income)
            .SumAsync(f => (decimal?)f.AmountBase) ?? 0m;

        var expenses = await transactions
            .Where(f => f.Type == TransactionType.Expense)
            .SumAsync(f => (decimal?)f.AmountBase) ?? 0m;

        var invoices = _financeDb.Invoices.AsNoTracking()
            .Where(i => i.IssuedAt >= periodFrom && i.IssuedAt <= periodTo);

        var invoicesIssued = await invoices.CountAsync();
        var invoicesPaid = await invoices.CountAsync(i => i.Status == InvoiceStatus.Paid);
        var unpaidAmount = await invoices
            .Where(i => i.Status == InvoiceStatus.Issued)
            .SumAsync(i => (decimal?)i.TotalAmount) ?? 0m;

        return new FinanceSummaryDto
        {
            Income = income,
            Expenses = expenses,
            NetProfit = income - expenses,
            InvoicesIssued = invoicesIssued,
            InvoicesPaid = invoicesPaid,
            UnpaidAmount = unpaidAmount,
            PeriodFrom = periodFrom,
            PeriodTo = periodTo,
        };
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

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
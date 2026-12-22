using ERP.Contracts.Common;
using ERP.Contracts.Finance;
using ERP.Core.Messaging;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Invoice management: listing, details, status transitions and the /sync
/// repair path. Stage 31 Крок 2 (ADR 0003): Finance never writes the Sales
/// schema — paying/voiding an invoice journals the InvoicePaid/InvoiceVoided
/// integration events (decision D1) and the Sales consumers apply
/// Order.PaymentStatus; /sync recreates missing invoices from Finance's own
/// committed-order projection instead of reading sales."Orders".
/// </summary>
public class InvoiceService(
    FinanceDbContext financeDb,
    IInvoiceCreationService invoiceCreation,
    IEventPublisher publisher,
    ICurrencyRateService currencyRateService,
    ILogger<InvoiceService> logger) : IInvoiceService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly IInvoiceCreationService _invoiceCreation = invoiceCreation;
    private readonly IEventPublisher _publisher = publisher;
    private readonly ICurrencyRateService _currencyRateService = currencyRateService;
    private readonly ILogger<InvoiceService> _logger = logger;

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
                Description = $"Оплата рахунку {invoice.Number} (замовлення #{invoice.OrderId})",
                InvoiceId = invoice.Id,
                SourceKey = $"invoice:{invoice.Id}:income",
                CreatedBy = "system",
                CreatedAt = DateTime.UtcNow,
            });
            await _financeDb.SaveChangesAsync();
        }

        // Stage 31 Крок 2 (ADR 0003): the payment fact leaves as an
        // integration event through the Stage 23 journal (decision D1); the
        // Sales consumers apply Order.PaymentStatus. Post-commit best
        // effort: a journal failure is logged, never a 500 — the invoice
        // state is already committed and the Admin outbox retry re-delivers
        // a journaled row. Note: in InProcess mode (no bus) the events have
        // no in-process counterpart, so the order sync needs the bus modes
        // (Dual/Broker, as the compose stack runs).
        if (newStatus == InvoiceStatus.Paid)
        {
            await PublishSafelyAsync(new InvoicePaidIntegrationEvent
            {
                InvoiceId = invoice.Id,
                OrderId = invoice.OrderId,
                Amount = invoice.TotalAmount,
                Currency = invoice.Currency,
            });
        }
        else if (newStatus == InvoiceStatus.Void)
        {
            await PublishSafelyAsync(new InvoiceVoidedIntegrationEvent
            {
                InvoiceId = invoice.Id,
                OrderId = invoice.OrderId,
                Reason = "Ручне сторнування інвойсу",
            });
        }

        var dto = await GetInvoiceAsync(id)
            ?? throw new InvalidOperationException("Інвойс не знайдено після оновлення.");

        // ADR 0003: the response does not guarantee the synchronous order
        // update — the UI shows «Синхронізація…» while re-reading.
        dto.PaymentSyncPending = true;
        return dto;
    }

    /// <summary>
    /// Journals an integration fact after the invoice change committed. A
    /// failure must not turn the committed state into a 500: log a warning —
    /// the invoice state remains the source of truth.
    /// <para>
    /// Generic on purpose: <see cref="IEventPublisher.PublishAsync{T}"/> keys
    /// the journal row off <c>typeof(T)</c>, so a base-typed parameter would
    /// store the wrong contract name (the tests caught exactly that).
    /// </para>
    /// </summary>
    private async Task PublishSafelyAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : IntegrationEvent
    {
        try
        {
            await _publisher.PublishAsync(message, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Не вдалося поставити в чергу подію {EventType}; стан інвойсу вже зафіксовано.",
                message.GetType().Name);
        }
    }

    public async Task<int> SyncInvoicesAsync()
    {
        // Stage 31 Крок 2 (ADR 0003): the repair path no longer reads
        // sales."Orders". finance."CommittedOrders" — Finance's own projection
        // of the OrderCommitted fact — lists the committed orders; sync
        // recreates the missing invoices through the same
        // IInvoiceCreationService the event path uses (idempotent per order,
        // header+lines in one transaction). Orders committed before the
        // projection migration have no row here: their invoices were already
        // created by the legacy path.
        var projections = await _financeDb.CommittedOrders
            .AsNoTracking()
            .Include(o => o.Lines)
            .OrderBy(o => o.OrderId)
            .ToListAsync();

        var invoiceOrderIds = await _financeDb.Invoices
            .AsNoTracking()
            .Select(i => i.OrderId)
            .ToHashSetAsync();

        var created = 0;
        foreach (var order in projections.Where(o => !invoiceOrderIds.Contains(o.OrderId)))
        {
            await _invoiceCreation.CreateForOrderAsync(new InvoiceCreationData
            {
                OrderId = order.OrderId,
                CustomerName = order.CustomerName,
                CustomerInfo = order.CustomerInfo,
                Subtotal = order.Subtotal,
                TotalAmount = order.TotalAmount,
                IssuedAt = order.CommittedAt,
                Items = order.Lines
                    .Select(l => new InvoiceCreationLine(l.ItemId, l.Code, l.Name, l.Quantity, l.UnitPrice))
                    .ToList(),
            });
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
}
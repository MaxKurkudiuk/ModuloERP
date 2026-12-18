using ERP.Core.Exceptions;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Sales.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Fiscalization orchestration (Stage 28 step 3): sends receipts to the
/// ПРРО providers, stores them in the <c>finance</c> schema and exposes the
/// list/reissue API. Provider failures are data (a <c>Failed</c> row with
/// <c>ErrorMessage</c>), never exceptions for the caller - the payment is
/// already recorded internally and the receipt can be reissued later.
/// </summary>
public class FiscalService(
    FinanceDbContext financeDb,
    ISalesService sales,
    [FromKeyedServices(FiscalOptions.CheckboxKey)] IFiscalProviderService checkbox,
    [FromKeyedServices(FiscalOptions.VchasnoCasaKey)] IFiscalProviderService vchasnoCasa,
    IOptions<FiscalOptions> options,
    ILogger<FiscalService> logger) : IFiscalService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly ISalesService _sales = sales;
    private readonly IFiscalProviderService _checkbox = checkbox;
    private readonly IFiscalProviderService _vchasnoCasa = vchasnoCasa;
    private readonly FiscalOptions _options = options.Value;
    private readonly ILogger<FiscalService> _logger = logger;

    public async Task<FiscalReceiptDto> IssueReceiptAsync(int orderId, CancellationToken cancellationToken = default)
    {
        // Idempotency: one receipt per order (unique index). A replayed event
        // or a duplicate trigger returns the existing row instead of creating
        // a second fiscal document.
        var existing = await _financeDb.FiscalReceipts
            .FirstOrDefaultAsync(r => r.OrderId == orderId, cancellationToken);
        if (existing is not null)
        {
            _logger.LogInformation(
                "Фіскальний чек для замовлення {OrderId} уже існує (Id={ReceiptId}); пропускаю.",
                orderId, existing.Id);
            return ToDto(existing);
        }

        // Sales owns the order: the amount and the customer name come from
        // there; a missing order surfaces as KeyNotFoundException and the
        // outbox retries the message.
        var order = await _sales.GetOrderAsync(orderId);

        var provider = _options.ActiveProvider;
        var now = DateTime.UtcNow;

        var receipt = new FiscalReceipt
        {
            OrderId = orderId,
            Provider = provider,
            Amount = order.TotalAmount,
            // Optimistic default; flipped to Sent when the provider answers.
            Status = FiscalReceiptStatus.Failed,
            SentAt = now,
            UpdatedAt = now,
        };

        try
        {
            var result = await ResolveProvider(provider).IssueAsync(
                new FiscalReceiptRequest
                {
                    OrderId = orderId,
                    Amount = order.TotalAmount,
                    Currency = "UAH",
                    CustomerName = order.CustomerName,
                    IssuedAt = now,
                },
                ResolveTarget(provider),
                cancellationToken);

            ApplyResult(receipt, result);
        }
        catch (FiscalApiException ex)
        {
            receipt.Status = FiscalReceiptStatus.Failed;
            receipt.ErrorMessage = Truncate(ex.Message, 2000);
            _logger.LogWarning(
                ex,
                "ПРРО {Provider} не зареєструвала чек для замовлення {OrderId}; чек збережено як Failed.",
                provider, orderId);
        }

        _financeDb.FiscalReceipts.Add(receipt);
        await _financeDb.SaveChangesAsync(cancellationToken);

        if (receipt.Status == FiscalReceiptStatus.Sent)
        {
            _logger.LogInformation(
                "Чек {ReceiptNumber} зареєстровано для замовлення {OrderId} ({Provider}).",
                receipt.ReceiptNumber, orderId, provider);
        }

        return ToDto(receipt);
    }

    public async Task<FiscalReceiptDto> ReissueReceiptAsync(int receiptId, CancellationToken cancellationToken = default)
    {
        var receipt = await _financeDb.FiscalReceipts
            .FirstOrDefaultAsync(r => r.Id == receiptId, cancellationToken)
            ?? throw new KeyNotFoundException($"Фіскальний чек з Id={receiptId} не знайдено.");

        // Only Failed receipts may be re-sent: a Sent/Acknowledged document
        // must never be duplicated at the provider.
        if (receipt.Status != FiscalReceiptStatus.Failed)
        {
            throw new InvalidOperationException(
                $"Повторно можна відправити лише чек зі статусом Failed " +
                $"(поточний статус: {receipt.Status}).");
        }

        var now = DateTime.UtcNow;

        // The customer name is best effort: if the order is gone the receipt
        // is still reissued without it.
        string? customerName = null;
        try
        {
            customerName = (await _sales.GetOrderAsync(receipt.OrderId)).CustomerName;
        }
        catch (KeyNotFoundException)
        {
            _logger.LogWarning(
                "Замовлення {OrderId} для чека {ReceiptId} не знайдено; чек переводиться без імені клієнта.",
                receipt.OrderId, receiptId);
        }

        try
        {
            var result = await ResolveProvider(receipt.Provider).IssueAsync(
                new FiscalReceiptRequest
                {
                    OrderId = receipt.OrderId,
                    Amount = receipt.Amount,
                    Currency = "UAH",
                    CustomerName = customerName,
                    IssuedAt = now,
                },
                ResolveTarget(receipt.Provider),
                cancellationToken);

            ApplyResult(receipt, result);
            receipt.SentAt = now;
        }
        catch (FiscalApiException ex)
        {
            // The attempt completed - the outcome is data, not an HTTP error:
            // the row stays Failed with a refreshed ErrorMessage.
            receipt.ErrorMessage = Truncate(ex.Message, 2000);
            _logger.LogWarning(ex, "Повторна відправка чека {ReceiptId} знову не вдалася.", receiptId);
        }

        receipt.UpdatedAt = now;
        await _financeDb.SaveChangesAsync(cancellationToken);

        return ToDto(receipt);
    }

    public async Task<PagedResult<FiscalReceiptDto>> GetReceiptsAsync(FiscalReceiptQuery query)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var receipts = _financeDb.FiscalReceipts
            .AsNoTracking()
            .AsQueryable();

        if (query.OrderId.HasValue)
        {
            receipts = receipts.Where(r => r.OrderId == query.OrderId.Value);
        }

        if (query.Provider.HasValue)
        {
            receipts = receipts.Where(r => r.Provider == query.Provider.Value);
        }

        if (query.Status.HasValue)
        {
            receipts = receipts.Where(r => r.Status == query.Status.Value);
        }

        var totalCount = await receipts.CountAsync();

        var items = await receipts
            .OrderByDescending(r => r.SentAt)
            .ThenByDescending(r => r.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<FiscalReceiptDto>
        {
            Items = items.Select(ToDto).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<FiscalReceiptDto> GetReceiptAsync(int id)
    {
        var receipt = await _financeDb.FiscalReceipts
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new KeyNotFoundException($"Фіскальний чек з Id={id} не знайдено.");

        return ToDto(receipt);
    }

    /// <summary>
    /// Configuration is the source of truth for keys and endpoints (no
    /// provider registry table - unlike delivery, the ПРРО choice is global
    /// via <see cref="FiscalOptions.ActiveProvider"/>).
    /// </summary>
    private FiscalApiTarget ResolveTarget(FiscalProvider provider)
    {
        var config = provider switch
        {
            FiscalProvider.Checkbox => _options.Checkbox,
            FiscalProvider.VchasnoCasa => _options.VchasnoCasa,
            _ => throw new InvalidOperationException($"Невідома служба фіскалізації: {provider}."),
        };

        if (string.IsNullOrWhiteSpace(config.ApiKey))
        {
            throw new FiscalApiException(
                $"API-ключ для {provider} не налаштований. " +
                $"Додайте Fiscal:{provider}:ApiKey через User Secrets.");
        }

        return new FiscalApiTarget(config.ApiKey, null);
    }

    private IFiscalProviderService ResolveProvider(FiscalProvider provider) => provider switch
    {
        FiscalProvider.Checkbox => _checkbox,
        FiscalProvider.VchasnoCasa => _vchasnoCasa,
        _ => throw new InvalidOperationException($"Невідома служба фіскалізації: {provider}."),
    };

    /// <summary>
    /// Copies the provider result onto the receipt and guards the column
    /// lengths (a longer answer would fail the SaveChanges with a raw 500).
    /// </summary>
    private static void ApplyResult(FiscalReceipt receipt, FiscalReceiptResult result)
    {
        if (result.ReceiptNumber is { Length: > 100 } || result.FiscalSign is { Length: > 200 })
        {
            throw new FiscalApiException(
                "ПРРО повернула занадто довгі реквізити чека (номер до 100, фіскальний знак до 200 символів).");
        }

        receipt.ReceiptNumber = result.ReceiptNumber;
        receipt.FiscalSign = result.FiscalSign;
        receipt.Status = FiscalReceiptStatus.Sent;
        receipt.ErrorMessage = null;
    }

    private static string? Truncate(string? value, int maxLength)
        => string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];

    private static FiscalReceiptDto ToDto(FiscalReceipt receipt) => new()
    {
        Id = receipt.Id,
        OrderId = receipt.OrderId,
        Provider = receipt.Provider,
        ReceiptNumber = receipt.ReceiptNumber,
        FiscalSign = receipt.FiscalSign,
        Amount = receipt.Amount,
        Status = receipt.Status,
        ErrorMessage = receipt.ErrorMessage,
        SentAt = receipt.SentAt,
        UpdatedAt = receipt.UpdatedAt,
    };
}

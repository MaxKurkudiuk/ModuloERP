using ERP.Modules.Finance.DTOs;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Invoice management: listing, details, status transitions and the /sync
/// repair path. Stage 31 Крок 2 (ADR 0003): no Sales dependencies — payment
/// facts leave as integration events and /sync reads Finance's own
/// committed-order projection.
/// </summary>
public interface IInvoiceService
{
    Task<PagedResult<InvoiceDto>> GetInvoicesAsync(InvoiceQuery query);
    Task<InvoiceDto?> GetInvoiceAsync(int id);
    Task<IReadOnlyList<InvoiceItemDto>> GetInvoiceItemsAsync(int invoiceId);
    Task<InvoiceDto> UpdateInvoiceStatusAsync(int id, string status);
    Task<int> SyncInvoicesAsync();

    // Stage 19.3: income/expense accounting.
    Task<PagedResult<FinancialTransactionDto>> GetFinancialTransactionsAsync(TransactionQuery query);
    Task<FinancialTransactionDto> CreateFinancialTransactionAsync(CreateFinancialTransactionDto dto, string createdBy);
    Task<FinancialTransactionDto?> GetFinancialTransactionAsync(int id);
    Task<FinanceSummaryDto> GetFinanceSummaryAsync(DateTime? from, DateTime? to);
}

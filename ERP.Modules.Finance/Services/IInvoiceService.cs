using ERP.Modules.Finance.DTOs;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Invoice management: listing, details, status transitions and sync with Sales.
/// Read-only access to SalesDbContext — no writes to the sales schema.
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

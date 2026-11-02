using ERP.Modules.Finance.DTOs;

namespace ERP.Modules.Finance.Services;

public interface IInvoiceService
{
    Task<PagedResult<InvoiceDto>> GetInvoicesAsync(InvoiceQuery query);
    Task<InvoiceDto?> GetInvoiceAsync(int id);
    Task<IReadOnlyList<InvoiceItemDto>> GetInvoiceItemsAsync(int invoiceId);
    Task<InvoiceDto> UpdateInvoiceStatusAsync(int id, string status);
    Task<int> SyncInvoicesAsync();
}

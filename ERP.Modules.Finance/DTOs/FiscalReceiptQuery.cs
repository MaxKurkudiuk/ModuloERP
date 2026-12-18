using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.DTOs;

// Binds from the query string (GET /api/fiscal/receipts). Paging is clamped
// in the service; null filters mean "no filter".
public class FiscalReceiptQuery
{
    public int? OrderId { get; set; }
    public FiscalProvider? Provider { get; set; }
    public FiscalReceiptStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

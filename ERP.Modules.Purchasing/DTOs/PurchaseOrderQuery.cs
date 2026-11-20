using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.DTOs;

// Binds from the query string (GET /api/purchasing/orders). Paging is clamped
// in the service; null filters mean "no filter". Date filters use the same
// FromDate/ToDate names as the Inventory/Finance journals.
public class PurchaseOrderQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public PurchaseOrderStatus? Status { get; set; }
    public int? SupplierId { get; set; }
    public int? WarehouseId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
}

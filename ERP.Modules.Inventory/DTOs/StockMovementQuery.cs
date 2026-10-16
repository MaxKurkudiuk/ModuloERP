using ERP.Modules.Inventory.Entities;

namespace ERP.Modules.Inventory.DTOs;

// Binds from the query string (GET /api/stocks/movements). Out-of-range
// paging is clamped in the service; null means "no filter".
public class StockMovementQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int? WarehouseId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public StockMovementType? Type { get; set; }
}

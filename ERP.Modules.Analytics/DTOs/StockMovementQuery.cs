using ERP.Modules.Analytics.Entities;

namespace ERP.Modules.Analytics.DTOs;

// Analytics-owned mirror of the Inventory movement query (Stage 31 Крок 3):
// GET /api/stocks/movements binds this from the query string; the Type enum
// is the Analytics mirror (same member names and values — the wire format is
// unchanged). Out-of-range paging is clamped in the handler; null means
// "no filter".
public class StockMovementQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
    public int? WarehouseId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public StockMovementType? Type { get; set; }
}

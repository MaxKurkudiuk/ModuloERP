namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Analytics-owned mirror of the Inventory <c>StockDto</c> used by
/// GET /api/stocks/{warehouseId} (Stage 31 Крок 3): identical property names
/// and order — the JSON is unchanged. <c>Id</c> is the read-model row id (an
/// opaque key; no caller derives behaviour from it).
/// </summary>
public class StockLevelDto
{
    public int Id { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public int ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string ItemCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

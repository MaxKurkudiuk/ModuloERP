namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Denormalized stock row for <c>GET /api/stocks/{warehouseId}</c> and the
/// low-stock dashboard (Stage 22). Unique on <c>(WarehouseId, ItemId)</c>;
/// item/warehouse names are snapshots refreshed by the projector.
/// </summary>
public class StockLevelReadModel
{
    public int Id { get; set; }
    public int WarehouseId { get; set; }
    public int ItemId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

using ERP.Modules.Analytics.Entities;

namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Analytics-owned mirror of the Inventory movement DTO (Stage 31 Крок 3):
/// identical property names and order and the same numeric enum
/// serialization — the GET /api/stocks/movements JSON is unchanged.
/// </summary>
public class StockMovementDto
{
    public int Id { get; set; }
    public StockMovementType Type { get; set; }
    public int Quantity { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public int SourceWarehouseId { get; set; }
    public string SourceWarehouseName { get; set; } = string.Empty;
    public int? TargetWarehouseId { get; set; }
    public string? TargetWarehouseName { get; set; }
    // External document that produced the movement (Stage 20), e.g. "PO-123".
    // NULL for manual adjustments/transfers.
    public string? Reference { get; set; }
}

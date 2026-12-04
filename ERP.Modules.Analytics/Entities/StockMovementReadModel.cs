using ERP.Modules.Inventory.Entities;

namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Read-side copy of an append-only <c>inventory."StockMovements"</c> row
/// (Stage 22). <see cref="MovementId"/> is the source id, so replaying the
/// journal is idempotent. Item/warehouse names are snapshots taken at
/// projection time; historical rows are never rewritten by a rename.
/// </summary>
public class StockMovementReadModel
{
    public int MovementId { get; set; }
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

    public string? Reference { get; set; }
    public DateTime ProjectedAt { get; set; } = DateTime.UtcNow;
}

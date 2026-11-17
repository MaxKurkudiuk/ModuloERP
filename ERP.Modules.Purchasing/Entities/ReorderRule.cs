namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Per-(warehouse,item) reorder threshold (Stage 20). One priority supplier per pair.
/// Stock levels are read from inventory.Stocks; this table only stores the rule.
/// </summary>
public class ReorderRule
{
    public int Id { get; set; }
    public int WarehouseId { get; set; }
    public int ItemId { get; set; } // Logical reference to core."Items".Id
    public int SupplierId { get; set; }
    public int MinQuantity { get; set; } // Trigger threshold
    public int TargetQuantity { get; set; } // Desired stock after replenishment
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

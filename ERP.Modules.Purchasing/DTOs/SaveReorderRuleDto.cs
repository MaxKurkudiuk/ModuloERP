namespace ERP.Modules.Purchasing.DTOs;

// POST/PUT payload for a reorder rule. IsActive lets PUT reactivate a rule that
// was soft-deactivated (the unique (WarehouseId, ItemId) index keeps the row).
public class SaveReorderRuleDto
{
    public int WarehouseId { get; set; }
    public int ItemId { get; set; }
    public int SupplierId { get; set; }
    public int MinQuantity { get; set; } // Trigger threshold
    public int TargetQuantity { get; set; } // Desired stock after replenishment
    public bool IsActive { get; set; } = true;
}

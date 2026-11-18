namespace ERP.Modules.Purchasing.DTOs;

// Read model for GET /api/purchasing/reorder-rules. Names are joined at read
// time (warehouse from Inventory, item from Core, supplier from Purchasing).
public class ReorderRuleDto
{
    public int Id { get; set; }
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = "—";
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "—";
    public string ItemName { get; set; } = "—";
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = "—";
    public int MinQuantity { get; set; }
    public int TargetQuantity { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

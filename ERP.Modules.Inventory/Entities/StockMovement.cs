namespace ERP.Modules.Inventory.Entities;

public class StockMovement
{
    public int Id { get; set; }
    public int SourceWarehouseId { get; set; }
    public int? TargetWarehouseId { get; set; }
    public int ItemId { get; set; } // Logical reference to core_items.Id
    public StockMovementType Type { get; set; }
    public int Quantity { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigations only within its own module; audit rows outlive warehouses
    // (see configuration: delete is restricted, never cascaded).
    public Warehouse? SourceWarehouse { get; set; }
    public Warehouse? TargetWarehouse { get; set; }
}

namespace ERP.Modules.Inventory.Entities;

public class Stock
{
    public int Id { get; set; }
    public int WarehouseId { get; set; }
    public int ItemId { get; set; } // Logical reference to core_items.Id
    public int Quantity { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation property only within its own module
    public Warehouse? Warehouse { get; set; }
}

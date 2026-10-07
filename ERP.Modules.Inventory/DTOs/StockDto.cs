namespace ERP.Modules.Inventory.DTOs;

public class StockDto
{
    public int Id { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public int ItemId { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string ItemCode { get; set; } = string.Empty;
    public int Quantity { get; set; }
}

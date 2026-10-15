namespace ERP.Modules.Inventory.DTOs;

public class TransferStockDto
{
    public int FromWarehouseId { get; set; }
    public int ToWarehouseId { get; set; }
    public int ItemId { get; set; }
    public int Quantity { get; set; }
}

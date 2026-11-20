namespace ERP.Modules.Purchasing.DTOs;

public class CreatePurchaseOrderItemDto
{
    public int ItemId { get; set; }
    public int Quantity { get; set; }
    public decimal? UnitCost { get; set; } // Null = take the active supplier price
}

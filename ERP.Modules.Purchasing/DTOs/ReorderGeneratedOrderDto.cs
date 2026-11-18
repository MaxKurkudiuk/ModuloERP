namespace ERP.Modules.Purchasing.DTOs;

// A Draft order created by a reorder run (Source = AutoReorder).
public class ReorderGeneratedOrderDto
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public int ItemCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "UAH";
}

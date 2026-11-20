namespace ERP.Modules.Purchasing.DTOs;

// Price-list row. ItemCode/ItemName are read-joined from core."Items" and are
// never stored in the purchasing schema.
public class SupplierItemDto
{
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public decimal UnitCost { get; set; }
    public string Currency { get; set; } = "UAH";
    public int MinOrderQuantity { get; set; }
    public int? LeadTimeDays { get; set; }
    public bool IsActive { get; set; }
    public DateTime UpdatedAt { get; set; }
}

namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Current price-list position for one supplier/item pair (Stage 20).
/// ItemId is a logical reference to core."Items".Id — no cross-schema FK.
/// Names/codes are not duplicated here; they are joined from Core when reading.
/// </summary>
public class SupplierItem
{
    public int Id { get; set; }
    public int SupplierId { get; set; }
    public int ItemId { get; set; } // Logical reference to core."Items".Id
    public decimal UnitCost { get; set; } // numeric(14,2)
    public string Currency { get; set; } = "UAH"; // ISO 4217, inherited from the supplier
    public int MinOrderQuantity { get; set; } = 1; // ≥1
    public int? LeadTimeDays { get; set; } // Null = use the supplier default
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Supplier? Supplier { get; set; }
}

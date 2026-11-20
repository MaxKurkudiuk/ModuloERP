namespace ERP.Modules.Purchasing.DTOs;

// One active reorder rule evaluated against current stock (GET
// /api/purchasing/reorder/suggestions). CanGenerate=false always carries a
// Ukrainian SkipReason for display; SuggestedQuantity is 0 in that case.
public class ReorderSuggestionDto
{
    public int RuleId { get; set; }
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = "—";
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "—";
    public string ItemName { get; set; } = "—";
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = "—";
    public int CurrentQuantity { get; set; }
    public int MinQuantity { get; set; }
    public int TargetQuantity { get; set; }
    public int SuggestedQuantity { get; set; }
    public decimal? UnitCost { get; set; }
    public string? Currency { get; set; }
    public bool CanGenerate { get; set; }
    public string? SkipReason { get; set; }
}

namespace ERP.Modules.Purchasing.DTOs;

// PUT /api/purchasing/suppliers/{id}/items/{itemId}. Currency is intentionally
// absent: SupplierItem.Currency is inherited from the supplier (Stage 20 keeps
// one currency per supplier), so a mismatch is impossible by construction.
public class UpsertSupplierItemDto
{
    public decimal UnitCost { get; set; }
    public int MinOrderQuantity { get; set; } = 1;
    public int? LeadTimeDays { get; set; }
}

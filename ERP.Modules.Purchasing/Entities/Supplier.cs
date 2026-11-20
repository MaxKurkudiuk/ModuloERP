namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Supplier master data (Stage 20). Commercial terms and the price list live
/// here; purchase orders keep snapshots so history survives master-data changes.
/// Suppliers are deactivated (IsActive=false), never physically deleted.
/// Code is stored upper-case so the unique index is effectively case-insensitive.
/// </summary>
public class Supplier
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty; // Unique, ≤32
    public string Name { get; set; } = string.Empty; // ≤200
    public string ContactPerson { get; set; } = string.Empty; // ≤200
    public string Email { get; set; } = string.Empty; // ≤200
    public string Phone { get; set; } = string.Empty; // ≤50
    public string Address { get; set; } = string.Empty; // ≤300
    public int PaymentTermsDays { get; set; } // ≥0, days until payment is due
    public string DeliveryTerms { get; set; } = string.Empty; // ≤200
    public decimal MinOrderAmount { get; set; } // numeric(14,2)
    public string Currency { get; set; } = "UAH"; // ISO 4217, one currency per supplier in Stage 20
    public int LeadTimeDays { get; set; } // ≥0, default delivery lead time
    public bool IsActive { get; set; } = true;
    public string Notes { get; set; } = string.Empty; // ≤1000
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

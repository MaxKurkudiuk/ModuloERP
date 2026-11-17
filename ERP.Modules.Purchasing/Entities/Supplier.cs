namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Supplier master data (Stage 20). Commercial terms and price lists land in
/// step 2; this step only establishes identity and lifecycle.
/// Suppliers are deactivated (IsActive=false), never physically deleted.
/// </summary>
public class Supplier
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty; // Unique, ≤32
    public string Name { get; set; } = string.Empty; // ≤200
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

namespace ERP.Modules.Purchasing.DTOs;

// Listing row (GET /api/purchasing/suppliers). Mirrors the Supplier entity
// without the free-text notes/address detail.
public class SupplierDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ContactPerson { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public int PaymentTermsDays { get; set; }
    public string Currency { get; set; } = "UAH";
    public int LeadTimeDays { get; set; }
    public decimal MinOrderAmount { get; set; }
    public bool IsActive { get; set; }
    public DateTime UpdatedAt { get; set; }
}
